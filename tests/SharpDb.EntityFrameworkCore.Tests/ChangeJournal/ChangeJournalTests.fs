namespace SharpDb.EntityFrameworkCore.Tests.ChangeJournal

open System
open System.ComponentModel
open Microsoft.Data.Sqlite
open Microsoft.EntityFrameworkCore
open SharpDb
open SharpDb.EntityFrameworkCore
open SharpDb.EntityFrameworkCore.Repositories
open Xunit

module ChangeJournalTests =

    type JournalEntity() =
        member val Id = 0 with get, set
        member val Name = "" with get, set

    type JournalNotifyingEntity() =
        let propertyChanging =
            Event<PropertyChangingEventHandler, PropertyChangingEventArgs>()

        let propertyChanged = Event<PropertyChangedEventHandler, PropertyChangedEventArgs>()
        let mutable id = 0
        let mutable name = ""
        let mutable stamp = 0

        member this.Stamp
            with get () = stamp
            and set v =
                propertyChanging.Trigger(this, PropertyChangingEventArgs("Stamp"))
                stamp <- v
                propertyChanged.Trigger(this, PropertyChangedEventArgs("Stamp"))

        member this.Id
            with get () = id
            and set v =
                propertyChanging.Trigger(this, PropertyChangingEventArgs("Id"))
                id <- v
                propertyChanged.Trigger(this, PropertyChangedEventArgs("Id"))

        member this.Name
            with get () = name
            and set v =
                propertyChanging.Trigger(this, PropertyChangingEventArgs("Name"))
                name <- v
                propertyChanged.Trigger(this, PropertyChangedEventArgs("Name"))

        interface INotifyPropertyChanging with
            [<CLIEvent>]
            member _.PropertyChanging = propertyChanging.Publish

        interface INotifyPropertyChanged with
            [<CLIEvent>]
            member _.PropertyChanged = propertyChanged.Publish

    type JournalDbContext(ctx: DbContextOptions<JournalDbContext>) =
        inherit DbContext(ctx)

        [<Microsoft.FSharp.Core.DefaultValue>]
        val mutable Entities: DbSet<JournalEntity>

        [<Microsoft.FSharp.Core.DefaultValue>]
        val mutable NotifyingEntities: DbSet<JournalNotifyingEntity>

        override _.OnModelCreating(modelBuilder: ModelBuilder) =
            modelBuilder.Entity<JournalEntity>().HasKey("Id") |> ignore

            modelBuilder.Entity<JournalEntity>().Property(_.Id).ValueGeneratedOnAdd()
            |> ignore

            modelBuilder.Entity<JournalNotifyingEntity>().HasKey("Id") |> ignore

            modelBuilder.Entity<JournalNotifyingEntity>().Property(_.Stamp).HasDefaultValue(7)
            |> ignore

            modelBuilder.Entity<JournalNotifyingEntity>().Property(_.Id).ValueGeneratedOnAdd()
            |> ignore

    type JournalUnitOfWork(ctxFactory: IDbContextFactory<JournalDbContext>) =
        inherit UnitOfWork<JournalDbContext>(ctxFactory)
        member this.PrivateContext = this.DbContext

        member this.Repository =
            this.GetRepository(fun ctx -> DefaultRepository<JournalEntity>(ctx))

        member this.NotifyingRepository =
            this.GetRepository(fun ctx -> DefaultRepository<JournalNotifyingEntity>(ctx))

    type SqliteJournalContextFactory() =
        let connection =
            new SqliteConnection($"Data Source={Guid.NewGuid()};mode=memory;cache=shared;")

        interface IDisposable with
            member _.Dispose() =
                if connection.State = System.Data.ConnectionState.Open then
                    connection.Close()

                connection.Dispose()

        interface IDbContextFactory<JournalDbContext> with
            member _.CreateDbContext() =
                if connection.State <> System.Data.ConnectionState.Open then
                    connection.Open()

                let options =
                    DbContextOptionsBuilder<JournalDbContext>().UseSqlite(connection).Options

                let ctx = new JournalDbContext(options)
                ctx.Database.EnsureCreated() |> ignore
                ctx

    let private seedEntity (uow: JournalUnitOfWork) (name: string) =
        let entity = JournalEntity(Name = name)
        uow.Repository.Add(entity)
        uow.SaveChanges() |> ignore
        entity

    [<Fact>]
    let ``InTransaction rollback restores modified property values without save`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"

        let result =
            uow.InTransaction(fun () ->
                entity.Name <- "Changed"
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal("Original", entity.Name)
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)

    [<Fact>]
    let ``InTransaction rollback restores Modified state and values`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"

        let result =
            uow.InTransaction(fun () ->
                entity.Name <- "Changed"
                uow.Repository.Update(entity)
                Assert.Equal(EntityState.Modified, uow.PrivateContext.Entry(entity).State)
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal("Original", entity.Name)
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)

    [<Fact>]
    let ``InTransaction rollback restores Deleted entity`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "ToDelete"

        let result =
            uow.InTransaction(fun () ->
                uow.Repository.Delete(entity)
                Assert.Equal(EntityState.Deleted, uow.PrivateContext.Entry(entity).State)
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)

        Assert.True(
            uow.PrivateContext.Set<JournalEntity>()
            |> Seq.exists (fun e -> e.Name = "ToDelete")
        )

    [<Fact>]
    let ``InTransaction rollback restores Detached entity state`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"

        let result =
            uow.InTransaction(fun () ->
                uow.Repository.Detach(entity)
                Assert.Equal(EntityState.Detached, uow.PrivateContext.Entry(entity).State)
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)

    [<Fact>]
    let ``InTransaction nested savepoint rolls back only inner changes`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let mutable innerEntity = Unchecked.defaultof<JournalEntity>

        let result =
            uow.InTransaction(fun () ->
                let outerEntity = JournalEntity(Name = "Outer")
                uow.Repository.Add(outerEntity)
                uow.SaveChanges() |> ignore

                let inner =
                    uow.InTransaction(fun () ->
                        innerEntity <- JournalEntity(Name = "Inner")
                        uow.Repository.Add(innerEntity)
                        uow.SaveChanges() |> ignore
                        ActionState.Abort("inner boom"))

                Assert.False(inner.IsSuccess)
                Assert.Equal(EntityState.Detached, uow.PrivateContext.Entry(innerEntity).State)
                ActionState.Complete())

        Assert.True(result.IsSuccess)

        Assert.True(
            uow.PrivateContext.Set<JournalEntity>()
            |> Seq.exists (fun e -> e.Name = "Outer")
        )

        Assert.False(
            uow.PrivateContext.Set<JournalEntity>()
            |> Seq.exists (fun e -> e.Name = "Inner")
        )

    [<Fact>]
    let ``Sequential transactions restore independently`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"

        let aborted =
            uow.InTransaction(fun () ->
                entity.Name <- "Aborted"
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal("Original", entity.Name)

        let committed =
            uow.InTransaction(fun () ->
                entity.Name <- "Committed"
                uow.SaveChanges() |> ignore
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.Equal("Committed", entity.Name)

        Assert.True(
            uow.PrivateContext.Set<JournalEntity>()
            |> Seq.exists (fun e -> e.Name = "Committed")
        )

    [<Fact>]
    let ``DiscardChanges inside transaction restores values and keeps tracker`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"

        let result =
            uow.InTransaction(fun () ->
                entity.Name <- "Changed"
                uow.DiscardChanges()
                Assert.Equal("Original", entity.Name)
                ActionState.Complete())

        Assert.True(result.IsSuccess)
        Assert.Equal("Original", entity.Name)
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)
        Assert.NotEmpty(uow.PrivateContext.ChangeTracker.Entries())

    [<Fact>]
    let ``InTransaction rollback restores notifying entity property values without save`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = JournalNotifyingEntity()
        entity.Name <- "Original"
        uow.NotifyingRepository.Add(entity)
        uow.SaveChanges() |> ignore

        let result =
            uow.InTransaction(fun () ->
                entity.Name <- "Changed"
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal("Original", entity.Name)
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)

    [<Fact>]
    let ``InTransaction rollback restores multiple sequential property changes`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"

        let result =
            uow.InTransaction(fun () ->
                entity.Name <- "Changed1"
                entity.Name <- "Changed2"
                entity.Name <- "Changed3"
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal("Original", entity.Name)
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)

    [<Fact>]
    let ``InTransaction rollback resets autogenerated key after save`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let mutable added = Unchecked.defaultof<JournalEntity>
        let mutable savedId = 0

        let result =
            uow.InTransaction(fun () ->
                added <- JournalEntity(Name = "Temp")
                uow.Repository.Add(added)
                uow.SaveChanges() |> ignore
                savedId <- added.Id
                Assert.True(savedId > 0)
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.NotEqual(savedId, added.Id)
        Assert.Equal(EntityState.Detached, uow.PrivateContext.Entry(added).State)
        Assert.False(
            uow.PrivateContext.Set<JournalEntity>()
            |> Seq.exists (fun e -> e.Name = "Temp")
        )

    [<Fact>]
    let ``InTransaction rollback resets autogenerated key for notifying entity`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let mutable added = Unchecked.defaultof<JournalNotifyingEntity>
        let mutable savedId = 0

        let result =
            uow.InTransaction(fun () ->
                added <- JournalNotifyingEntity()
                added.Name <- "Temp"
                uow.NotifyingRepository.Add(added)
                uow.SaveChanges() |> ignore
                savedId <- added.Id
                Assert.True(savedId > 0)
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.NotEqual(savedId, added.Id)
        Assert.Equal(EntityState.Detached, uow.PrivateContext.Entry(added).State)
        Assert.False(
            uow.PrivateContext.Set<JournalNotifyingEntity>()
            |> Seq.exists (fun e -> e.Name = "Temp")
        )

    [<Fact>]
    let ``Re-adding rolled back entity assigns new autogenerated key`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = JournalEntity(Name = "Reused")
        let mutable savedId = 0

        let aborted =
            uow.InTransaction(fun () ->
                uow.Repository.Add(entity)
                uow.SaveChanges() |> ignore
                savedId <- entity.Id
                Assert.True(savedId > 0)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.NotEqual(savedId, entity.Id)
        Assert.Equal(EntityState.Detached, uow.PrivateContext.Entry(entity).State)

        let committed =
            uow.InTransaction(fun () ->
                uow.Repository.Add(entity)
                let saveResult = uow.SaveChanges()
                Assert.True(saveResult.IsSuccess, $"SaveChanges failed: {saveResult.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.True(entity.Id > 0, $"Id={entity.Id} state={uow.PrivateContext.Entry(entity).State}")
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)
        Assert.Equal(
            1,
            uow.PrivateContext.Set<JournalEntity>()
            |> Seq.filter (fun e -> e.Name = "Reused")
            |> Seq.length
        )

    [<Fact>]
    let ``Nested savepoint rollback resets autogenerated key`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let mutable innerEntity = Unchecked.defaultof<JournalEntity>
        let mutable savedId = 0

        let result =
            uow.InTransaction(fun () ->
                let outerEntity = JournalEntity(Name = "Outer")
                uow.Repository.Add(outerEntity)
                uow.SaveChanges() |> ignore

                let inner =
                    uow.InTransaction(fun () ->
                        innerEntity <- JournalEntity(Name = "Inner")
                        uow.Repository.Add(innerEntity)
                        uow.SaveChanges() |> ignore
                        savedId <- innerEntity.Id
                        Assert.True(savedId > 0)
                        ActionState.Abort("inner boom"))

                Assert.False(inner.IsSuccess)
                Assert.NotEqual(savedId, innerEntity.Id)
                Assert.Equal(EntityState.Detached, uow.PrivateContext.Entry(innerEntity).State)
                ActionState.Complete())

        Assert.True(result.IsSuccess)
        Assert.False(
            uow.PrivateContext.Set<JournalEntity>()
            |> Seq.exists (fun e -> e.Name = "Inner")
        )

    [<Fact>]
    let ``InTransaction rollback resets temporary key of unsaved entity so re-add works`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = JournalEntity(Name = "Unsaved")

        let aborted =
            uow.InTransaction(fun () ->
                uow.Repository.Add(entity)
                Assert.True(entity.Id <> 0) // EF temporary placeholder
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal(0, entity.Id)

        let committed =
            uow.InTransaction(fun () ->
                uow.Repository.Add(entity)
                let saveResult = uow.SaveChanges()
                Assert.True(saveResult.IsSuccess, $"SaveChanges failed: {saveResult.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.True(entity.Id > 0)

    [<Fact>]
    let ``InTransaction rollback resets database-generated non-key value of notifying entity`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = JournalNotifyingEntity()
        entity.Name <- "Defaulted"

        let aborted =
            uow.InTransaction(fun () ->
                uow.NotifyingRepository.Add(entity)
                uow.SaveChanges() |> ignore
                Assert.Equal(7, entity.Stamp) // generated by the database default
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal(0, entity.Stamp)

    [<Fact>]
    let ``Nested savepoint rollback keeps outer unsaved Added entity saveable`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let outer = JournalEntity(Name = "Outer")

        let result =
            uow.InTransaction(fun () ->
                uow.Repository.Add(outer)

                let inner = uow.InTransaction(fun () -> ActionState.Abort("inner boom"))
                Assert.False(inner.IsSuccess)
                Assert.Equal(EntityState.Added, uow.PrivateContext.Entry(outer).State)

                let saveResult = uow.SaveChanges()
                Assert.True(saveResult.IsSuccess, $"SaveChanges failed: {saveResult.Error}")
                ActionState.Complete())

        Assert.True(result.IsSuccess)
        Assert.True(outer.Id > 0)

    [<Fact>]
    let ``Nested savepoint rollback keeps outer unsaved Added notifying entity saveable`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let outer = JournalNotifyingEntity()
        outer.Name <- "Outer"

        let result =
            uow.InTransaction(fun () ->
                uow.NotifyingRepository.Add(outer)

                let inner = uow.InTransaction(fun () -> ActionState.Abort("inner boom"))
                Assert.False(inner.IsSuccess)
                Assert.Equal(EntityState.Added, uow.PrivateContext.Entry(outer).State)

                let saveResult = uow.SaveChanges()
                Assert.True(saveResult.IsSuccess, $"SaveChanges failed: {saveResult.Error}")
                ActionState.Complete())

        Assert.True(result.IsSuccess)
        Assert.True(outer.Id > 0)

    [<Fact>]
    let ``InTransaction rollback restores values of tracked entity modified and saved`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"

        let result =
            uow.InTransaction(fun () ->
                entity.Name <- "Changed"
                uow.SaveChanges() |> ignore
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal("Original", entity.Name)
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)

    [<Fact>]
    let ``InTransaction rollback keeps original values of entity that was already Modified`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"
        entity.Name <- "Pending"
        uow.Repository.Update(entity)

        let result =
            uow.InTransaction(fun () ->
                entity.Name <- "Changed"
                uow.SaveChanges() |> ignore
                ActionState.Abort("boom"))

        let entry = uow.PrivateContext.Entry(entity)
        Assert.False(result.IsSuccess)
        Assert.Equal("Pending", entity.Name)
        Assert.Equal(EntityState.Modified, entry.State)
        Assert.Equal("Original", entry.OriginalValues.GetValue<string>("Name"))

    [<Fact>]
    let ``Nested rollback restores values saved in the outer transaction`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"

        let outer =
            uow.InTransaction(fun () ->
                entity.Name <- "Outer"
                uow.SaveChanges() |> ignore

                let inner =
                    uow.InTransaction(fun () ->
                        entity.Name <- "Inner"
                        uow.SaveChanges() |> ignore
                        ActionState.Abort("inner boom"))

                let entry = uow.PrivateContext.Entry(entity)
                Assert.False(inner.IsSuccess)
                Assert.Equal("Outer", entity.Name)
                Assert.Equal(EntityState.Unchanged, entry.State)
                Assert.Equal("Outer", entry.OriginalValues.GetValue<string>("Name"))
                ActionState.Complete())

        Assert.True(outer.IsSuccess)
        Assert.Equal("Outer", entity.Name)

    [<Fact>]
    let ``Nested rollback then outer rollback restores values from before both`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"

        let outer =
            uow.InTransaction(fun () ->
                entity.Name <- "Outer"
                uow.SaveChanges() |> ignore

                let inner =
                    uow.InTransaction(fun () ->
                        entity.Name <- "Inner"
                        uow.SaveChanges() |> ignore
                        ActionState.Abort("inner boom"))

                Assert.False(inner.IsSuccess)
                Assert.Equal("Outer", entity.Name)
                ActionState.Abort("outer boom"))

        let entry = uow.PrivateContext.Entry(entity)
        Assert.False(outer.IsSuccess)
        Assert.Equal("Original", entity.Name)
        Assert.Equal(EntityState.Unchanged, entry.State)
        Assert.Equal("Original", entry.OriginalValues.GetValue<string>("Name"))

    [<Fact>]
    let ``Nested rollback restores notifying entity values saved in the outer transaction`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = JournalNotifyingEntity()
        entity.Name <- "Original"
        uow.NotifyingRepository.Add(entity)
        uow.SaveChanges() |> ignore

        let outer =
            uow.InTransaction(fun () ->
                entity.Name <- "Outer"
                uow.SaveChanges() |> ignore

                let inner =
                    uow.InTransaction(fun () ->
                        entity.Name <- "Inner"
                        uow.SaveChanges() |> ignore
                        ActionState.Abort("inner boom"))

                Assert.False(inner.IsSuccess)
                Assert.Equal("Outer", entity.Name)
                Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)
                ActionState.Abort("outer boom"))

        Assert.False(outer.IsSuccess)
        Assert.Equal("Original", entity.Name)
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)

    [<Fact>]
    let ``Sibling and deeper nested scopes restore notifying entity values step by step`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = JournalNotifyingEntity()
        entity.Name <- "Original"
        uow.NotifyingRepository.Add(entity)
        uow.SaveChanges() |> ignore
        let seen = System.Collections.Generic.List<string>()

        let outer =
            uow.InTransaction(fun () ->
                entity.Name <- "Outer"
                uow.SaveChanges() |> ignore

                // sibling 1: nested two levels deep, inner-most aborts, middle commits
                uow.InTransaction(fun () ->
                    entity.Name <- "Middle"
                    uow.SaveChanges() |> ignore

                    uow.InTransaction(fun () ->
                        entity.Name <- "Deep"
                        uow.SaveChanges() |> ignore
                        ActionState.Abort("deep boom"))
                    |> ignore

                    seen.Add(entity.Name)
                    ActionState.Complete())
                |> ignore

                // sibling 2: aborts
                uow.InTransaction(fun () ->
                    entity.Name <- "Sibling"
                    uow.SaveChanges() |> ignore
                    ActionState.Abort("sibling boom"))
                |> ignore

                seen.Add(entity.Name)
                ActionState.Abort("outer boom"))

        Assert.False(outer.IsSuccess)
        Assert.Equal<string list>([ "Middle"; "Middle" ], List.ofSeq seen)
        Assert.Equal("Original", entity.Name)
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(entity).State)

    [<Fact>]
    let ``Savepoint id follows the transaction nesting level`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let seen = System.Collections.Generic.List<string>()
        let mutable journal = Unchecked.defaultof<SharpDb.EntityFrameworkCore.ChangeJournal>

        let savepointId () =
            typeof<SharpDb.EntityFrameworkCore.ChangeJournal>
                .GetField("_currentSavepointId", System.Reflection.BindingFlags.Instance ||| System.Reflection.BindingFlags.NonPublic)
                .GetValue(journal)
            :?> int

        let record (label: string) =
            let ctx = TransactionContext.GetCurrent(uow.PrivateContext.Database)
            journal <- ctx.ChangeJournal
            seen.Add($"{label}={savepointId ()}")

        let scope (label: string) (outcome: unit -> ActionState) (body: unit -> unit) =
            uow.InTransaction(fun () ->
                record $"{label}:enter"
                body ()
                record $"{label}:exit"
                outcome ())
            |> ignore

        let commit () = ActionState.Complete()
        let abort () = ActionState.Abort("boom")

        scope "L1" commit (fun () ->
            scope "L2a" commit (fun () -> scope "L3" abort ignore)
            record "after-L2a"
            scope "L2b" abort (fun () -> scope "L3" commit ignore)
            record "after-L2b")

        Assert.Equal<string list>(
            [ "L1:enter=1"
              "L2a:enter=2"
              "L3:enter=3"
              "L3:exit=3"
              "L2a:exit=2"
              "after-L2a=1"
              "L2b:enter=2"
              "L3:enter=3"
              "L3:exit=3"
              "L2b:exit=2"
              "after-L2b=1"
              "L1:exit=1" ],
            List.ofSeq seen
        )

        // Level 0: every scope has ended
        Assert.Equal(0, savepointId ())

    [<Fact>]
    let ``Journal stops listening to the change tracker after the outermost transaction ends`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let mutable journal = Unchecked.defaultof<SharpDb.EntityFrameworkCore.ChangeJournal>

        let opCount () =
            let ops =
                typeof<SharpDb.EntityFrameworkCore.ChangeJournal>
                    .GetField("_ops", System.Reflection.BindingFlags.Instance ||| System.Reflection.BindingFlags.NonPublic)
                    .GetValue(journal)
                    :?> System.Collections.ICollection

            ops.Count

        uow.InTransaction(fun () ->
            journal <- (TransactionContext.GetCurrent(uow.PrivateContext.Database)).ChangeJournal
            uow.InTransaction(fun () -> ActionState.Complete()) |> ignore
            ActionState.Complete())
        |> ignore

        let before = opCount ()

        // Tracked after the transaction: must not be recorded by the finished journal
        uow.Repository.Add(JournalEntity(Name = "After"))

        Assert.Equal(before, opCount ())

    [<Fact>]
    let ``InTransaction rollback restores entity that was modified and then marked Deleted before the transaction`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"
        entity.Name <- "Pending"
        uow.Repository.Update(entity)
        uow.Repository.Delete(entity)
        Assert.Equal(EntityState.Deleted, uow.PrivateContext.Entry(entity).State)

        let result =
            uow.InTransaction(fun () ->
                let saved = uow.SaveChanges()
                Assert.True(saved.IsSuccess, $"SaveChanges failed: {saved.Error}")
                Assert.Equal(EntityState.Detached, uow.PrivateContext.Entry(entity).State)
                ActionState.Abort("boom"))

        let entry = uow.PrivateContext.Entry(entity)
        Assert.False(result.IsSuccess)
        Assert.Equal(EntityState.Deleted, entry.State)
        Assert.Equal("Pending", entity.Name)
        Assert.Equal("Original", entry.OriginalValues.GetValue<string>("Name"))

        // The delete was rolled back in the database too: committing it now removes the row
        let committed =
            uow.InTransaction(fun () ->
                let saved = uow.SaveChanges()
                Assert.True(saved.IsSuccess, $"SaveChanges failed: {saved.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.Equal(0, (uow.PrivateContext.Set<JournalEntity>() |> Seq.length))

    [<Fact>]
    let ``Rollback restores values of entity already Added and modified before the transaction`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = JournalEntity(Name = "A")
        uow.Repository.Add(entity)
        entity.Name <- "B" // modified after Add, before the transaction

        let aborted =
            uow.InTransaction(fun () ->
                entity.Name <- "C"
                uow.SaveChanges() |> ignore
                Assert.True(entity.Id > 0)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal("B", entity.Name)
        Assert.Equal(EntityState.Added, uow.PrivateContext.Entry(entity).State)
        Assert.Equal(0, entity.Id)

        let committed =
            uow.InTransaction(fun () ->
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.Equal("B", (uow.PrivateContext.Set<JournalEntity>() |> Seq.exactlyOne).Name)

    [<Fact>]
    let ``Rollback restores values of notifying entity already Added and modified before the transaction`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = JournalNotifyingEntity()
        entity.Name <- "A"
        uow.NotifyingRepository.Add(entity)
        entity.Name <- "B"

        let aborted =
            uow.InTransaction(fun () ->
                entity.Name <- "C"
                uow.SaveChanges() |> ignore
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal("B", entity.Name)
        Assert.Equal(EntityState.Added, uow.PrivateContext.Entry(entity).State)
        Assert.Equal(0, entity.Id)

        let committed =
            uow.InTransaction(fun () ->
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.Equal("B", (uow.PrivateContext.Set<JournalNotifyingEntity>() |> Seq.exactlyOne).Name)

    [<Fact>]
    let ``Rollback of entity attached inside the transaction keeps values set before attaching`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = JournalEntity(Name = "A")
        entity.Name <- "B" // detached, untracked: the journal cannot know about it

        let aborted =
            uow.InTransaction(fun () ->
                entity.Name <- "C" // still untracked
                uow.Repository.Add(entity)
                entity.Name <- "D" // tracked from here on
                uow.SaveChanges() |> ignore
                ActionState.Abort("boom"))

        // Values changed before the entity was tracked cannot be rolled back
        Assert.False(aborted.IsSuccess)
        Assert.Equal(EntityState.Detached, uow.PrivateContext.Entry(entity).State)
        Assert.Equal("C", entity.Name)
        Assert.Equal(0, entity.Id)

    [<Fact>]
    let ``Rollback of manually detached modified entity re-attached inside the transaction`` () =
        use dbContextFactory = new SqliteJournalContextFactory()
        use uow = new JournalUnitOfWork(dbContextFactory)
        let entity = seedEntity uow "Original"
        entity.Name <- "Edited"
        uow.PrivateContext.Entry(entity).State <- EntityState.Detached

        let aborted =
            uow.InTransaction(fun () ->
                uow.Repository.Update(entity)
                uow.SaveChanges() |> ignore
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal(EntityState.Detached, uow.PrivateContext.Entry(entity).State)
        Assert.Equal("Edited", entity.Name)

        // the update itself was rolled back in the database
        let stored = uow.PrivateContext.Set<JournalEntity>().AsNoTracking() |> Seq.exactlyOne
        Assert.Equal("Original", stored.Name)
