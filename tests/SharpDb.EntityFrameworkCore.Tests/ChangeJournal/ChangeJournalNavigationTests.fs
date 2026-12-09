namespace SharpDb.EntityFrameworkCore.Tests.ChangeJournal

open System
open System.ComponentModel
open Microsoft.Data.Sqlite
open Microsoft.EntityFrameworkCore
open SharpDb
open SharpDb.EntityFrameworkCore
open Xunit

module ChangeJournalNavigationTests =

    type Order() =
        member val Id = 0 with get, set
        member val Name = "" with get, set
        member val Lines = ResizeArray<OrderLine>() with get, set
        member val Tags = ResizeArray<Tag>() with get, set

    and OrderLine() =
        member val Id = 0 with get, set
        member val OrderId = 0 with get, set
        member val Order = Unchecked.defaultof<Order> with get, set
        member val Sku = "" with get, set

    and Tag() =
        member val Id = 0 with get, set
        member val Name = "" with get, set
        member val Orders = ResizeArray<Order>() with get, set

    type NotifyingOrderLine() =
        let propertyChanging =
            Event<PropertyChangingEventHandler, PropertyChangingEventArgs>()

        let mutable id = 0
        let mutable orderId = 0
        let mutable order = Unchecked.defaultof<Order>
        let mutable sku = ""

        member this.Id
            with get () = id
            and set v =
                propertyChanging.Trigger(this, PropertyChangingEventArgs("Id"))
                id <- v

        member this.OrderId
            with get () = orderId
            and set v =
                propertyChanging.Trigger(this, PropertyChangingEventArgs("OrderId"))
                orderId <- v

        member this.Order
            with get () = order
            and set v =
                propertyChanging.Trigger(this, PropertyChangingEventArgs("Order"))
                order <- v

        member this.Sku
            with get () = sku
            and set v =
                propertyChanging.Trigger(this, PropertyChangingEventArgs("Sku"))
                sku <- v

        interface INotifyPropertyChanging with
            [<CLIEvent>]
            member _.PropertyChanging = propertyChanging.Publish

    type NavDbContext(ctx: DbContextOptions<NavDbContext>) =
        inherit DbContext(ctx)

        [<Microsoft.FSharp.Core.DefaultValue>] val mutable Orders: DbSet<Order>
        [<Microsoft.FSharp.Core.DefaultValue>] val mutable OrderLines: DbSet<OrderLine>
        [<Microsoft.FSharp.Core.DefaultValue>] val mutable Tags: DbSet<Tag>
        [<Microsoft.FSharp.Core.DefaultValue>] val mutable NotifyingOrderLines: DbSet<NotifyingOrderLine>

        override _.OnModelCreating(modelBuilder: ModelBuilder) =
            modelBuilder.Entity<Order>() |> ignore
            modelBuilder.Entity<OrderLine>() |> ignore
            modelBuilder.Entity<Tag>() |> ignore
            modelBuilder.Entity<NotifyingOrderLine>() |> ignore
            modelBuilder.Entity<Order>().HasMany("Tags").WithMany("Orders") |> ignore

    type NavUnitOfWork(ctxFactory: IDbContextFactory<NavDbContext>) =
        inherit UnitOfWork<NavDbContext>(ctxFactory)
        member this.PrivateContext = this.DbContext

    type SqliteNavContextFactory() =
        let connection =
            new SqliteConnection($"Data Source={Guid.NewGuid()};mode=memory;cache=shared;")

        interface IDisposable with
            member _.Dispose() =
                if connection.State = System.Data.ConnectionState.Open then
                    connection.Close()

                connection.Dispose()

        interface IDbContextFactory<NavDbContext> with
            member _.CreateDbContext() =
                if connection.State <> System.Data.ConnectionState.Open then
                    connection.Open()

                let options = DbContextOptionsBuilder<NavDbContext>().UseSqlite(connection).Options
                let ctx = new NavDbContext(options)
                ctx.Database.EnsureCreated() |> ignore
                ctx

    [<Fact>]
    let ``InTransaction rollback preserves navigations of added entity graph`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order = Order(Name = "new")
        let line1 = OrderLine(Sku = "a")
        let line2 = OrderLine(Sku = "b")
        line1.Order <- order
        line2.Order <- order
        order.Lines.Add(line1)
        order.Lines.Add(line2)

        let result =
            uow.InTransaction(fun () ->
                uow.PrivateContext.Set<Order>().Add(order) |> ignore
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal(2, order.Lines.Count)
        Assert.Same(order, line1.Order)
        Assert.Same(order, line2.Order)

    [<Fact>]
    let ``InTransaction rollback restores state and navigations of entity changed to Added`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let seed = Order(Name = "seed")
        seed.Lines.Add(OrderLine(Sku = "s0"))
        uow.PrivateContext.Set<Order>().Add(seed) |> ignore
        uow.SaveChanges() |> ignore

        let order =
            uow.PrivateContext.Set<Order>().Include("Lines")
            |> Seq.cast<Order>
            |> Seq.find (fun o -> o.Name = "seed")

        let result =
            uow.InTransaction(fun () ->
                uow.PrivateContext.Entry(order).State <- EntityState.Added
                order.Lines.Add(OrderLine(Sku = "x"))
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal(EntityState.Unchanged, uow.PrivateContext.Entry(order).State)
        Assert.Equal(1, order.Lines.Count)

    [<Fact>]
    let ``InTransaction rollback restores reference navigation changed during transaction`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order1 = Order(Name = "o1")
        let order2 = Order(Name = "o2")
        uow.PrivateContext.Set<Order>().AddRange(order1, order2)
        uow.SaveChanges() |> ignore

        let line = OrderLine(Sku = "ref")

        let result =
            uow.InTransaction(fun () ->
                uow.PrivateContext.Set<OrderLine>().Add(line) |> ignore
                line.Order <- order2
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Null(line.Order)
        Assert.Equal(EntityState.Detached, uow.PrivateContext.Entry(line).State)

    [<Fact>]
    let ``InTransaction nested rollback preserves navigations of inner entity graph`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let mutable tmp = Unchecked.defaultof<Order>
        let mutable tmpLine = Unchecked.defaultof<OrderLine>

        let result =
            uow.InTransaction(fun () ->
                let outer = Order(Name = "outer")
                outer.Lines.Add(OrderLine(Sku = "o"))
                uow.PrivateContext.Set<Order>().Add(outer) |> ignore

                let inner =
                    uow.InTransaction(fun () ->
                        tmp <- Order(Name = "tmp")
                        tmpLine <- OrderLine(Sku = "t")
                        tmpLine.Order <- tmp
                        tmp.Lines.Add(tmpLine)
                        uow.PrivateContext.Set<Order>().Add(tmp) |> ignore
                        ActionState.Abort("inner boom"))

                Assert.False(inner.IsSuccess)
                Assert.Equal(1, tmp.Lines.Count)
                Assert.Same(tmp, tmpLine.Order)
                ActionState.Complete())

        Assert.True(result.IsSuccess)

    [<Fact>]
    let ``DiscardChanges preserves navigations of added entity graph`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order = Order(Name = "discard")
        let line = OrderLine(Sku = "d")
        line.Order <- order
        order.Lines.Add(line)

        let result =
            uow.InTransaction(fun () ->
                uow.PrivateContext.Set<Order>().Add(order) |> ignore
                uow.DiscardChanges()
                ActionState.Complete())

        Assert.True(result.IsSuccess)
        Assert.Equal(1, order.Lines.Count)
        Assert.Same(order, line.Order)

    [<Fact>]
    let ``InTransaction rollback restores reference navigation set from null`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order = Order(Name = "target")
        uow.PrivateContext.Set<Order>().Add(order) |> ignore
        uow.SaveChanges() |> ignore

        let line = OrderLine(Sku = "nullref")
        uow.PrivateContext.Set<OrderLine>().Add(line) |> ignore
        uow.SaveChanges() |> ignore
        Assert.Null(line.Order)

        let result =
            uow.InTransaction(fun () ->
                line.Order <- order
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Null(line.Order)
        Assert.Equal(0, order.Lines.Count)

    [<Fact>]
    let ``InTransaction rollback restores swapped reference navigation`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order1 = Order(Name = "o1")
        let order2 = Order(Name = "o2")
        uow.PrivateContext.Set<Order>().AddRange(order1, order2) |> ignore
        uow.SaveChanges() |> ignore

        let line = OrderLine(Sku = "swap")
        uow.PrivateContext.Set<OrderLine>().Add(line) |> ignore
        line.Order <- order1
        uow.SaveChanges() |> ignore

        let result =
            uow.InTransaction(fun () ->
                line.Order <- order2
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Same(order1, line.Order)
        Assert.Equal(1, order1.Lines.Count)
        Assert.Equal(0, order2.Lines.Count)

    [<Fact>]
    let ``InTransaction rollback restores removed collection item`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order = Order(Name = "coll")
        let line1 = OrderLine(Sku = "a")
        let line2 = OrderLine(Sku = "b")
        order.Lines.Add(line1)
        order.Lines.Add(line2)
        uow.PrivateContext.Set<Order>().Add(order) |> ignore
        uow.SaveChanges() |> ignore

        let result =
            uow.InTransaction(fun () ->
                order.Lines.Remove(line1) |> ignore
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal(2, order.Lines.Count)
        Assert.Contains(line1, order.Lines)
        Assert.Contains(line2, order.Lines)

    [<Fact>]
    let ``InTransaction rollback restores collection after SaveChanges`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order = Order(Name = "saved")
        order.Lines.Add(OrderLine(Sku = "s"))
        uow.PrivateContext.Set<Order>().Add(order) |> ignore
        uow.SaveChanges() |> ignore

        let mutable newLine = Unchecked.defaultof<OrderLine>
        let result =
            uow.InTransaction(fun () ->
                newLine <- OrderLine(Sku = "n")
                uow.PrivateContext.Set<OrderLine>().Add(newLine) |> ignore
                newLine.Order <- order
                uow.SaveChanges() |> ignore
                Assert.Equal(2, order.Lines.Count)
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal(1, order.Lines.Count)
        Assert.Equal(EntityState.Detached, uow.PrivateContext.Entry(newLine).State)

    [<Fact>]
    let ``InTransaction rollback restores collection navigation set to null`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order = Order(Name = "nullcoll")
        order.Lines.Add(OrderLine(Sku = "a"))
        order.Lines.Add(OrderLine(Sku = "b"))
        uow.PrivateContext.Set<Order>().Add(order) |> ignore
        uow.SaveChanges() |> ignore

        let result =
            uow.InTransaction(fun () ->
                order.Lines <- null
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.NotNull(order.Lines)
        Assert.Equal(2, order.Lines.Count)

    [<Fact>]
    let ``InTransaction rollback restores skip navigation`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order = Order(Name = "m2m")
        let tag = Tag(Name = "t1")
        order.Tags.Add(tag)
        uow.PrivateContext.Set<Order>().Add(order) |> ignore
        uow.SaveChanges() |> ignore

        let result =
            uow.InTransaction(fun () ->
                order.Tags.Remove(tag) |> ignore
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Equal(1, order.Tags.Count)
        Assert.Same(tag, Seq.head order.Tags)

    [<Fact>]
    let ``InTransaction rollback restores navigation of notifying entity`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order1 = Order(Name = "n1")
        let order2 = Order(Name = "n2")
        uow.PrivateContext.Set<Order>().AddRange(order1, order2) |> ignore
        uow.SaveChanges() |> ignore

        let line = NotifyingOrderLine()
        line.Sku <- "n"
        uow.PrivateContext.Set<NotifyingOrderLine>().Add(line) |> ignore
        line.Order <- order1
        uow.SaveChanges() |> ignore

        let result =
            uow.InTransaction(fun () ->
                line.Order <- order2
                ActionState.Abort("boom"))

        Assert.False(result.IsSuccess)
        Assert.Same(order1, line.Order)

    [<Fact>]
    let ``Retry after rollback saves added graph with collection and many-to-many navigations`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order = Order(Name = "retry")
        let line1 = OrderLine(Sku = "a", Order = order)
        let line2 = OrderLine(Sku = "b", Order = order)
        let tag = Tag(Name = "t")
        order.Lines.Add(line1)
        order.Lines.Add(line2)
        order.Tags.Add(tag)
        tag.Orders.Add(order)

        let aborted =
            uow.InTransaction(fun () ->
                uow.PrivateContext.Set<Order>().Add(order) |> ignore
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                Assert.True(order.Id > 0 && line1.Id > 0 && line2.Id > 0 && tag.Id > 0)
                Assert.Equal(order.Id, line1.OrderId)
                ActionState.Abort("transient"))

        // Everything is back to its pre-attempt state and the graph is intact
        Assert.False(aborted.IsSuccess)
        Assert.Equal(0, order.Id)
        Assert.Equal(0, line1.Id)
        Assert.Equal(0, line2.Id)
        Assert.Equal(0, tag.Id)
        Assert.Equal(0, line1.OrderId)
        Assert.Equal(2, order.Lines.Count)
        Assert.Equal(1, order.Tags.Count)
        Assert.Same(order, line1.Order)
        Assert.Same(tag, order.Tags.[0])

        // The retry saves the complete graph
        let committed =
            uow.InTransaction(fun () ->
                uow.PrivateContext.Set<Order>().Add(order) |> ignore
                let r = uow.SaveChanges()
                Assert.True(r.IsSuccess, $"SaveChanges failed: {r.Error}")
                ActionState.Complete())

        Assert.True(committed.IsSuccess)
        uow.PrivateContext.ChangeTracker.Clear()

        let saved =
            uow.PrivateContext.Set<Order>().Include("Lines").Include("Tags") |> Seq.exactlyOne

        Assert.Equal("retry", saved.Name)
        Assert.Equal(2, saved.Lines.Count)
        Assert.Equal(1, saved.Tags.Count)
        Assert.Equal(1, (uow.PrivateContext.Set<Order>() |> Seq.length))
        Assert.Equal(2, (uow.PrivateContext.Set<OrderLine>() |> Seq.length))

    [<Fact>]
    let ``Nested rollback keeps outer saved collection while restoring inner collection changes`` () =
        use dbContextFactory = new SqliteNavContextFactory()
        use uow = new NavUnitOfWork(dbContextFactory)
        let order = Order(Name = "outer")
        let kept = OrderLine(Sku = "kept", Order = order)
        order.Lines.Add(kept)

        let outer =
            uow.InTransaction(fun () ->
                uow.PrivateContext.Set<Order>().Add(order) |> ignore
                uow.SaveChanges() |> ignore

                let inner =
                    uow.InTransaction(fun () ->
                        let extra = OrderLine(Sku = "extra", Order = order)
                        order.Lines.Add(extra)
                        uow.SaveChanges() |> ignore
                        ActionState.Abort("inner boom"))

                Assert.False(inner.IsSuccess)
                Assert.Equal(1, order.Lines.Count)
                Assert.Same(kept, order.Lines.[0])
                Assert.True(order.Id > 0 && kept.Id > 0)
                ActionState.Complete())

        Assert.True(outer.IsSuccess)
        Assert.Equal(1, (uow.PrivateContext.Set<OrderLine>() |> Seq.length))
