namespace SharpDb.EntityFrameworkCore.Tests.ChangeJournal

open System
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

    and OrderLine() =
        member val Id = 0 with get, set
        member val OrderId = 0 with get, set
        member val Order = Unchecked.defaultof<Order> with get, set
        member val Sku = "" with get, set

    type NavDbContext(ctx: DbContextOptions<NavDbContext>) =
        inherit DbContext(ctx)

        [<DefaultValue>] val mutable Orders: DbSet<Order>
        [<DefaultValue>] val mutable OrderLines: DbSet<OrderLine>

        override _.OnModelCreating(modelBuilder: ModelBuilder) =
            modelBuilder.Entity<Order>() |> ignore
            modelBuilder.Entity<OrderLine>() |> ignore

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
