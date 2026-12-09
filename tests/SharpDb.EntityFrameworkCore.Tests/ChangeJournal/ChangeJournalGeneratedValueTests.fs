namespace SharpDb.EntityFrameworkCore.Tests.ChangeJournal

open System
open System.ComponentModel
open Microsoft.Data.Sqlite
open Microsoft.EntityFrameworkCore
open SharpDb
open SharpDb.EntityFrameworkCore
open SharpDb.EntityFrameworkCore.Repositories
open Xunit

module ChangeJournalGeneratedValueTests =

    [<AllowNullLiteral>]
    type GuidKeyEntity() =
        member val Id = Guid.Empty with get, set
        member val Name = "" with get, set

    type SentinelKeyEntity() =
        member val Id = -1 with get, set
        member val Name = "" with get, set

    type CompositeKeyEntity() =
        member val Part = "" with get, set
        member val Seq = 0 with get, set
        member val Name = "" with get, set

    [<AllowNullLiteral>]
    type ParentEntity() =
        member val Id = 0 with get, set
        member val Name = "" with get, set

    [<AllowNullLiteral>]
    type ChildEntity() =
        member val Id = 0 with get, set
        member val ParentId = 0 with get, set
        member val Parent: ParentEntity = null with get, set

    type StringKeyEntity() =
        member val Id: string = null with get, set
        member val Name = "" with get, set

    type ConvertedIdentityEntity() =
        member val Id = 0 with get, set
        member val Name = "" with get, set

    type TrimmedKeyEntity() =
        member val Id = "" with get, set
        member val Name = "" with get, set

    [<AllowNullLiteral>]
    type NotifyBase() =
        let changing = Event<PropertyChangingEventHandler, PropertyChangingEventArgs>()
        let changed = Event<PropertyChangedEventHandler, PropertyChangedEventArgs>()
        member this.Changing(name: string) = changing.Trigger(this, PropertyChangingEventArgs(name))
        member this.Changed(name: string) = changed.Trigger(this, PropertyChangedEventArgs(name))

        interface INotifyPropertyChanging with
            [<CLIEvent>]
            member _.PropertyChanging = changing.Publish

        interface INotifyPropertyChanged with
            [<CLIEvent>]
            member _.PropertyChanged = changed.Publish

    [<AllowNullLiteral>]
    type NotifyingParent() =
        inherit NotifyBase()
        let mutable id = 0
        member this.Id with get () = id and set v = this.Changing "Id"; id <- v; this.Changed "Id"

    [<AllowNullLiteral>]
    type NotifyingChild() =
        inherit NotifyBase()
        let mutable id = 0
        let mutable parentId = 0
        let mutable parent: NotifyingParent = null
        member this.Id with get () = id and set v = this.Changing "Id"; id <- v; this.Changed "Id"
        member this.ParentId with get () = parentId and set v = this.Changing "ParentId"; parentId <- v; this.Changed "ParentId"
        member this.Parent with get () = parent and set v = this.Changing "Parent"; parent <- v; this.Changed "Parent"

    type NotifyingComputed() =
        inherit NotifyBase()
        let mutable id = 0
        let mutable name = ""
        let mutable computed: string = null
        member this.Id with get () = id and set v = this.Changing "Id"; id <- v; this.Changed "Id"
        member this.Name with get () = name and set v = this.Changing "Name"; name <- v; this.Changed "Name"
        member this.Computed with get () = computed and set v = this.Changing "Computed"; computed <- v; this.Changed "Computed"

    type PlainComputed() =
        member val Id = 0 with get, set
        member val Name = "" with get, set
        member val Computed: string = null with get, set

    type PlainDefault() =
        member val Id = 0 with get, set
        member val Name = "" with get, set
        member val Stamp = 0 with get, set

    type GeneratedValueDbContext(options: DbContextOptions<GeneratedValueDbContext>) =
        inherit DbContext(options)

        override _.OnModelCreating(b: ModelBuilder) =
            b.Entity<GuidKeyEntity>().HasKey("Id") |> ignore
            b.Entity<GuidKeyEntity>().Property(_.Id).ValueGeneratedOnAdd() |> ignore

            b.Entity<SentinelKeyEntity>().HasKey("Id") |> ignore
            b.Entity<SentinelKeyEntity>().Property(_.Id).ValueGeneratedOnAdd().HasSentinel(-1) |> ignore

            b.Entity<CompositeKeyEntity>().HasKey("Part", "Seq") |> ignore
            b.Entity<CompositeKeyEntity>().Property(_.Part).ValueGeneratedNever() |> ignore
            b.Entity<CompositeKeyEntity>().Property(_.Seq).ValueGeneratedNever() |> ignore

            b.Entity<StringKeyEntity>().HasKey("Id") |> ignore
            b.Entity<StringKeyEntity>().Property(_.Id).ValueGeneratedOnAdd() |> ignore

            b.Entity<ConvertedIdentityEntity>().HasKey("Id") |> ignore
            b.Entity<ConvertedIdentityEntity>().Property(_.Id).ValueGeneratedOnAdd().HasConversion<int64>() |> ignore

            b.Entity<TrimmedKeyEntity>().HasKey("Id") |> ignore
            b.Entity<TrimmedKeyEntity>().Property(_.Id).ValueGeneratedNever().HasConversion((fun (v: string) -> v.TrimEnd()), (fun (v: string) -> v.TrimEnd())) |> ignore

            b.Entity<NotifyingParent>().HasKey("Id") |> ignore
            b.Entity<NotifyingParent>().Property(_.Id).ValueGeneratedOnAdd() |> ignore
            b.Entity<NotifyingChild>().HasKey("Id") |> ignore
            b.Entity<NotifyingChild>().Property(_.Id).ValueGeneratedOnAdd() |> ignore
            b.Entity<NotifyingChild>().HasOne(_.Parent).WithMany().HasForeignKey("ParentId") |> ignore

            b.Entity<PlainDefault>().HasKey("Id") |> ignore
            b.Entity<PlainDefault>().Property(_.Id).ValueGeneratedOnAdd() |> ignore
            b.Entity<PlainDefault>().Property(_.Stamp).HasDefaultValue(7) |> ignore

            b.Entity<PlainComputed>().HasKey("Id") |> ignore
            b.Entity<PlainComputed>().Property(_.Id).ValueGeneratedOnAdd() |> ignore
            b.Entity<PlainComputed>().Property(_.Computed).HasComputedColumnSql("Name || '!'", true) |> ignore
            b.Entity<NotifyingComputed>().HasKey("Id") |> ignore
            b.Entity<NotifyingComputed>().Property(_.Id).ValueGeneratedOnAdd() |> ignore
            b.Entity<NotifyingComputed>().Property(_.Computed).HasComputedColumnSql("Name || '!'", true) |> ignore

            b.Entity<ParentEntity>().HasKey("Id") |> ignore
            b.Entity<ParentEntity>().Property(_.Id).ValueGeneratedOnAdd() |> ignore
            b.Entity<ChildEntity>().HasKey("Id") |> ignore
            b.Entity<ChildEntity>().Property(_.Id).ValueGeneratedOnAdd() |> ignore

            b.Entity<ChildEntity>().HasOne(_.Parent).WithMany().HasForeignKey("ParentId")
            |> ignore

    type GeneratedValueUnitOfWork(factory: IDbContextFactory<GeneratedValueDbContext>) =
        inherit UnitOfWork<GeneratedValueDbContext>(factory)
        member this.Ctx = this.DbContext
        member this.Guids = this.GetRepository(fun c -> DefaultRepository<GuidKeyEntity>(c))
        member this.Sentinels = this.GetRepository(fun c -> DefaultRepository<SentinelKeyEntity>(c))
        member this.Composites = this.GetRepository(fun c -> DefaultRepository<CompositeKeyEntity>(c))
        member this.Strings = this.GetRepository(fun c -> DefaultRepository<StringKeyEntity>(c))
        member this.Converted = this.GetRepository(fun c -> DefaultRepository<ConvertedIdentityEntity>(c))
        member this.Trimmed = this.GetRepository(fun c -> DefaultRepository<TrimmedKeyEntity>(c))
        member this.NParents = this.GetRepository(fun c -> DefaultRepository<NotifyingParent>(c))
        member this.NChildren = this.GetRepository(fun c -> DefaultRepository<NotifyingChild>(c))
        member this.Defaults = this.GetRepository(fun c -> DefaultRepository<PlainDefault>(c))
        member this.PComputed = this.GetRepository(fun c -> DefaultRepository<PlainComputed>(c))
        member this.NComputed = this.GetRepository(fun c -> DefaultRepository<NotifyingComputed>(c))
        member this.Parents = this.GetRepository(fun c -> DefaultRepository<ParentEntity>(c))
        member this.Children = this.GetRepository(fun c -> DefaultRepository<ChildEntity>(c))

    type GeneratedValueContextFactory() =
        let connection =
            new SqliteConnection($"Data Source={Guid.NewGuid()};mode=memory;cache=shared;")

        interface IDisposable with
            member _.Dispose() =
                if connection.State = System.Data.ConnectionState.Open then
                    connection.Close()

                connection.Dispose()

        interface IDbContextFactory<GeneratedValueDbContext> with
            member _.CreateDbContext() =
                if connection.State <> System.Data.ConnectionState.Open then
                    connection.Open()

                let ctx =
                    new GeneratedValueDbContext(DbContextOptionsBuilder<GeneratedValueDbContext>().UseSqlite(connection).Options)

                ctx.Database.EnsureCreated() |> ignore
                ctx

    [<Fact>]
    let ``Generated Guid: rollback keeps re-add working and saves`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = GuidKeyEntity(Name = "G")

        let aborted =
            uow.InTransaction(fun () ->
                uow.Guids.Add(e)
                uow.SaveChanges() |> ignore
                Assert.NotEqual(Guid.Empty, e.Id)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal(EntityState.Detached, uow.Ctx.Entry(e).State)

        let committed =
            uow.InTransaction(fun () ->
                uow.Guids.Add(e)
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.NotEqual(Guid.Empty, e.Id)
        Assert.Equal(1, (uow.Ctx.Set<GuidKeyEntity>() |> Seq.length))

    [<Fact>]
    let ``Generated value with custom sentinel: rollback restores sentinel and re-add saves`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = SentinelKeyEntity(Name = "S")

        let aborted =
            uow.InTransaction(fun () ->
                uow.Sentinels.Add(e)
                uow.SaveChanges() |> ignore
                Assert.True(e.Id > 0)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal(-1, e.Id)

        let committed =
            uow.InTransaction(fun () ->
                uow.Sentinels.Add(e)
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.True(e.Id > 0)

    [<Fact>]
    let ``Generated value with custom sentinel: unsaved temporary value is reset to sentinel`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = SentinelKeyEntity(Name = "S")

        let aborted =
            uow.InTransaction(fun () ->
                uow.Sentinels.Add(e)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal(-1, e.Id)

    [<Fact>]
    let ``Client-set composite key (not generated) is kept as is on rollback`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = CompositeKeyEntity(Part = "A", Seq = 5, Name = "C")

        let aborted =
            uow.InTransaction(fun () ->
                uow.Composites.Add(e)
                uow.SaveChanges() |> ignore
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal("A", e.Part)
        Assert.Equal(5, e.Seq)

        let committed =
            uow.InTransaction(fun () ->
                uow.Composites.Add(e)
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)

    [<Fact>]
    let ``Generated foreign key (propagated from temporary principal key) is reset and graph re-adds`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let parent = ParentEntity(Name = "P")
        let child = ChildEntity(Parent = parent)

        let aborted =
            uow.InTransaction(fun () ->
                uow.Children.Add(child)
                uow.SaveChanges() |> ignore
                Assert.True(parent.Id > 0)
                Assert.Equal(parent.Id, child.ParentId)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal(0, parent.Id)
        Assert.Equal(0, child.Id)
        Assert.Equal(0, child.ParentId)
        Assert.Same(parent, child.Parent)

        let committed =
            uow.InTransaction(fun () ->
                uow.Children.Add(child)
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.True(parent.Id > 0)
        Assert.Equal(parent.Id, child.ParentId)
        Assert.Equal(1, (uow.Ctx.Set<ParentEntity>() |> Seq.length))

    [<Fact>]
    let ``Generated string: rollback keeps re-add working and saves`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = StringKeyEntity(Name = "Str")

        let aborted =
            uow.InTransaction(fun () ->
                uow.Strings.Add(e)
                uow.SaveChanges() |> ignore
                Assert.False(String.IsNullOrEmpty e.Id)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal(EntityState.Detached, uow.Ctx.Entry(e).State)

        let committed =
            uow.InTransaction(fun () ->
                uow.Strings.Add(e)
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.False(String.IsNullOrEmpty e.Id)
        Assert.Equal(1, (uow.Ctx.Set<StringKeyEntity>() |> Seq.length))

    [<Fact>]
    let ``Value-converted generated identity: rollback resets value and re-add saves`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = ConvertedIdentityEntity(Name = "Conv")

        let aborted =
            uow.InTransaction(fun () ->
                uow.Converted.Add(e)
                uow.SaveChanges() |> ignore
                Assert.True(e.Id > 0)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal(0, e.Id)

        let committed =
            uow.InTransaction(fun () ->
                uow.Converted.Add(e)
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.True(e.Id > 0)

    [<Fact>]
    let ``Value-converted client-set key (not generated) is kept on rollback`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = TrimmedKeyEntity(Id = "ABC   ", Name = "Trim")

        let aborted =
            uow.InTransaction(fun () ->
                uow.Trimmed.Add(e)
                uow.SaveChanges() |> ignore
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal("ABC   ", e.Id)

        let committed =
            uow.InTransaction(fun () ->
                uow.Trimmed.Add(e)
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)

    [<Fact>]
    let ``Generated database default (plain entity): value is reset on rollback and regenerated on re-add`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = PlainDefault(Name = "D")

        let aborted =
            uow.InTransaction(fun () ->
                uow.Defaults.Add(e)
                uow.SaveChanges() |> ignore
                Assert.Equal(7, e.Stamp)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal(0, e.Stamp)

        let committed =
            uow.InTransaction(fun () ->
                uow.Defaults.Add(e)
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.Equal(7, e.Stamp)
        Assert.Equal(1, (uow.Ctx.Set<PlainDefault>() |> Seq.length))

    [<Fact>]
    let ``Generated computed column (plain entity): reset when an added entity is rolled back`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = PlainComputed(Name = "Add")

        let aborted =
            uow.InTransaction(fun () ->
                uow.PComputed.Add(e)
                uow.SaveChanges() |> ignore
                Assert.Equal("Add!", e.Computed)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Null(e.Computed)

    [<Fact>]
    let ``Generated computed column (plain entity): restored when an update is rolled back`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = PlainComputed(Name = "Old")
        uow.PComputed.Add(e)
        uow.SaveChanges() |> ignore
        Assert.Equal("Old!", e.Computed)

        let aborted =
            uow.InTransaction(fun () ->
                e.Name <- "New"
                uow.SaveChanges() |> ignore
                Assert.Equal("New!", e.Computed)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal("Old", e.Name)
        Assert.Equal("Old!", e.Computed)

    [<Fact>]
    let ``Generated computed column (notifying entity): reset when an added entity is rolled back`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = NotifyingComputed(Name = "Add")

        let aborted =
            uow.InTransaction(fun () ->
                uow.NComputed.Add(e)
                uow.SaveChanges() |> ignore
                Assert.Equal("Add!", e.Computed)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Null(e.Computed)

    [<Fact>]
    let ``Generated computed column (notifying entity): restored when an update is rolled back`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let e = NotifyingComputed(Name = "Old")
        uow.NComputed.Add(e)
        uow.SaveChanges() |> ignore
        Assert.Equal("Old!", e.Computed)

        let aborted =
            uow.InTransaction(fun () ->
                e.Name <- "New"
                uow.SaveChanges() |> ignore
                Assert.Equal("New!", e.Computed)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal("Old", e.Name)
        Assert.Equal("Old!", e.Computed)

    [<Fact>]
    let ``Generated foreign key (notifying entities): reset and graph re-adds`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let parent = NotifyingParent()
        let child = NotifyingChild(Parent = parent)

        let aborted =
            uow.InTransaction(fun () ->
                uow.NChildren.Add(child)
                uow.SaveChanges() |> ignore
                Assert.True(parent.Id > 0)
                Assert.Equal(parent.Id, child.ParentId)
                ActionState.Abort("boom"))

        Assert.False(aborted.IsSuccess)
        Assert.Equal(0, parent.Id)
        Assert.Equal(0, child.Id)
        Assert.Equal(0, child.ParentId)
        Assert.Same(parent, child.Parent)

        let committed =
            uow.InTransaction(fun () ->
                uow.NChildren.Add(child)
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        Assert.True(parent.Id > 0)
        Assert.Equal(parent.Id, child.ParentId)

    [<Fact>]
    let ``Foreign key of already Modified dependent is restored with its original on rollback`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let p1 = ParentEntity(Name = "p1")
        let p2 = ParentEntity(Name = "p2")
        uow.Parents.Add(p1)
        uow.Parents.Add(p2)
        let child = ChildEntity(Parent = p1)
        uow.Children.Add(child)
        uow.SaveChanges() |> ignore

        // pending (not yet saved) re-parenting, done before the transaction like the generator does
        child.ParentId <- p2.Id
        uow.Children.Update(child)
        let entry = uow.Ctx.Entry(child)
        Assert.Equal(EntityState.Modified, entry.State)
        Assert.Equal(p1.Id, entry.OriginalValues.GetValue<int>("ParentId"))

        let result =
            uow.InTransaction(fun () ->
                let saved = uow.SaveChanges()
                Assert.True(saved.IsSuccess, $"SaveChanges failed: {saved.Error}")
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal(p2.Id, child.ParentId)
        Assert.Equal(EntityState.Modified, entry.State)
        Assert.Equal(p1.Id, entry.OriginalValues.GetValue<int>("ParentId"))

    [<Fact>]
    let ``Foreign key of already Modified notifying dependent is restored with its original on rollback`` () =
        use f = new GeneratedValueContextFactory()
        use uow = new GeneratedValueUnitOfWork(f)
        let p1 = NotifyingParent()
        let p2 = NotifyingParent()
        uow.NParents.Add(p1)
        uow.NParents.Add(p2)
        let child = NotifyingChild(Parent = p1)
        uow.NChildren.Add(child)
        uow.SaveChanges() |> ignore

        child.ParentId <- p2.Id
        uow.NChildren.Update(child)
        let entry = uow.Ctx.Entry(child)
        Assert.Equal(EntityState.Modified, entry.State)
        Assert.Equal(p1.Id, entry.OriginalValues.GetValue<int>("ParentId"))

        let result =
            uow.InTransaction(fun () ->
                let saved = uow.SaveChanges()
                Assert.True(saved.IsSuccess, $"SaveChanges failed: {saved.Error}")
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal(p2.Id, child.ParentId)
        Assert.Equal(EntityState.Modified, entry.State)
        Assert.Equal(p1.Id, entry.OriginalValues.GetValue<int>("ParentId"))
