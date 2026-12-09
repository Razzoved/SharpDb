# Core Contracts and Results

Namespace: `SharpDb`

## Unit of work

`IUnitOfWork` is a short-lived abstraction for database work:

```csharp
public interface IUnitOfWork : IDisposable
{
    DbTransactionResult SaveChanges();
    ValueTask<DbTransactionResult> SaveChangesAsync();
    void DiscardChanges();

    DbTransactionResult InTransaction(Action action);
    DbTransactionResult InTransaction(Func<ActionState> action);
    ValueTask<DbTransactionResult> InTransactionAsync(Func<Task> asyncAction);
    ValueTask<DbTransactionResult> InTransactionAsync(Func<Task<ActionState>> asyncAction);
}
```

`IUnitOfWorkFactory<T>` creates instances:

```csharp
public interface IUnitOfWorkFactory<out T> where T : IUnitOfWork
{
    T Create();
}
```

## Repository contracts

```csharp
public interface IRepository { }

public interface IRepository<in TEntity> : IRepository where TEntity : class
{
    void Attach(TEntity entity);
    void Detach(TEntity entity);
    void Add(TEntity entity, bool cascade = true);
    void Update(TEntity entity, bool cascade = true);
    void Delete(TEntity entity, bool cascade = true);
}
```

`Attach` marks an untracked entity as `Unchanged`; `Detach` removes it from change tracking. `cascade` controls whether EF should traverse the object graph.

## SQL runner contract

`ISqlRunner` exposes:

- `GetConnectionInfo()`
- `SingleAsync`, `RawSingleAsync`
- `FirstOrDefaultAsync`, `RawFirstOrDefaultAsync`
- `ManyAsync`, `RawManyAsync`
- `ExecuteAsync`, `RawExecuteAsync`

The EF Core `SqlRunner` implementation additionally supports stored procedures.

## Change journal

`IChangeJournal` is the minimal contract used by transaction rollback:

```csharp
void Start();
void Stop();
void Restore();
```

The EF Core implementation snapshots entity state, current/original values, generated values, and navigations.

## Result types

All implement `IDbResult`:

```csharp
public interface IDbResult
{
    bool IsSuccess { get; }
    IDbError Error { get; }
}
```

| Type | Data | Typical use |
|---|---|---|
| `DbQueryResult<T>` | `T Data` | Queries and scalar results |
| `DbExecResult` | `int AffectedRows` | Non-query SQL and bulk EF operations |
| `DbTransactionResult` | `long AffectedRows` | `SaveChanges` and transactions |

Factories:

- `Success(...)`
- `Failure(...)`

`DbQueryResult<T>.Failure` produces a safe default `Data` value: `""` for `string`, a new instance for arrays and other parameterless `IEnumerable` types, and `default(T)` otherwise.

## Error types

`IDbError` has `Message`, `Prefix`, `Set`, and `ToException`.

Implementations:

- `NoDbError` singleton for non-error state.
- `StringDbError` for simple messages.
- `ExceptionDbError` for exceptions; includes `Exception`, `Message`, and `IsTransient`.

`IDbError.AreEqual` compares errors symmetrically.

## ActionState

`ActionState` controls transaction commit/rollback when using the `Func<ActionState>` transaction overloads.

```csharp
ActionState.Complete();
ActionState.Abort(error);
ActionState.Abort("message");       // adds caller name/line
ActionState.AbortRaw("message");    // no caller metadata
```

`IsAborted` is true when an error is present.

## Exceptions

- `TransactionTransientException : TransactionException` wraps a transient `DbException`.
- `TransactionRollbackException : TransactionException` preserves the original `IDbError` and rollback exception.

## Result helpers

`ExceptionExtensions.ThrowIfFailed` converts failed results to exceptions:

```csharp
var users = await context.Users.ToListAsyncResult().ThrowIfFailed();
```

Overloads support `Task<TResult>`, `ValueTask<TResult>`, and error transformation via `Func<IDbError, IDbError>`.

Transient detection:

- `Exception.HasTransientDbError()`
- `Exception.GetTransientDbError()`

These inspect inner exceptions for `DbException.IsTransient` and SQL Server deadlock error `1205`.
