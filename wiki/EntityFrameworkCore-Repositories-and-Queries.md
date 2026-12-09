# EF Core Repositories and Queryable Results

Namespace: `SharpDb.EntityFrameworkCore.Repositories` and `SharpDb.EntityFrameworkCore`

## Repository<TEntity>

Base class for EF Core repositories.

```csharp
public abstract class Repository<TEntity>(DbContext context)
    : IRepository<TEntity> where TEntity : class
```

Protected members:

- `Context`
- `Set`
- `IsAddEnabled`
- `IsUpdateEnabled`
- `IsDeleteEnabled`

Operations:

- `Attach(entity)` — detached entities become `Unchanged`.
- `Detach(entity)` — removes entity from change tracking.
- `Add(entity, cascade)` — `DbSet.Add` or state-only add.
- `Update(entity, cascade)` — `DbSet.Update` or state-only modified/added.
- `Delete(entity, cascade)` — `DbSet.Remove` or state-only deleted/detached.

Capability flags can disable unsupported operations; disabled operations throw `NotSupportedException`.

## DefaultRepository<TEntity>

Ready-to-use repository for common reads:

```csharp
public sealed class DefaultRepository<TEntity>(DbContext context)
    : Repository<TEntity>(context) where TEntity : class
```

### Query methods

Each has expression, custom `Apply`, and projection overloads where applicable:

- `GetAsync` → `DbQueryResult<TEntity?>`
- `GetArrayAsync` → `DbQueryResult<TEntity[]>`
- `GetListAsync` → `DbQueryResult<List<TEntity>>`
- `CountAsync` → `DbQueryResult<int>`
- `ExistsAsync` → `DbQueryResult<bool>`

Projection overloads use delegates:

```csharp
public delegate IQueryable<TEntity> Apply(IQueryable<TEntity> query);
public delegate IQueryable<TProjection> Apply<out TProjection>(IQueryable<TEntity> query);
```

Example:

```csharp
var result = await repo.GetListAsync(
    q => q.Where(u => u.IsActive).Select(u => new UserDto(u.Id, u.Name)));
```

Unordered queries are ordered by `OrderByDefault` before materialization.

Obsolete aliases:

- `GetCountAsync` → `CountAsync`
- `GetExistsAsync` → `ExistsAsync`

## Queryable result extensions

`QueryableExtensions` wraps EF Core LINQ operators in result objects.

### Single/first/last

Sync:

- `SingleResult`, `SingleOrDefaultResult`
- `FirstResult`, `FirstOrDefaultResult`
- `LastResult`, `LastOrDefaultResult`

Async:

- `SingleAsyncResult`, `SingleOrDefaultAsyncResult`
- `FirstAsyncResult`, `FirstOrDefaultAsyncResult`
- `LastAsyncResult`, `LastOrDefaultAsyncResult`

All accept optional predicates and `CancellationToken` for async versions.

### Materialization

- `ToArrayResult`, `ToListResult`, `ToHashSetResult`, `ToDictionaryResult`
- Async: `ToArrayAsyncResult`, `ToListAsyncResult`, `ToDictionaryAsyncResult`

### Aggregates and predicates

- `CountResult`, `LongCountResult`, `AnyResult`, `AllResult`, `ContainsResult`
- `SumResult`, `AverageResult`, `MinResult`, `MaxResult`
- Async equivalents with `AsyncResult` suffix

### Bulk operations

- `ExecuteUpdateResult` / `ExecuteUpdateAsyncResult`
- `ExecuteDeleteResult` / `ExecuteDeleteAsyncResult`
- `ForEachAsyncResult`

`ExecuteUpdate` signature differs by target framework:

- .NET 8: `Expression<Func<SetPropertyCalls<T>, SetPropertyCalls<T>>>`
- .NET 10: `Action<UpdateSettersBuilder<T>>`

### Ordering

`OrderByDefault` / `OrderByDefaultDescending` order by:

1. Primary key properties, or
2. First defined index properties.

Ordering property names are cached per entity type.

## Error behavior

Queryable extensions catch exceptions and return failed `DbQueryResult`/`DbExecResult`.

Inside an active SharpDb transaction, transient database errors are converted to `TransactionTransientException` so retries can occur.
