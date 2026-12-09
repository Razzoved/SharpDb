# EF Core Unit of Work

Namespace: `SharpDb.EntityFrameworkCore`

## UnitOfWork<TContext>

`UnitOfWork<TContext>` is the main EF Core implementation of `IUnitOfWork`.

```csharp
public abstract class UnitOfWork<TContext>(IDbContextFactory<TContext> dbContextFactory)
    : IUnitOfWork where TContext : DbContext
```

Key members:

- `Sql` — lazily created `SqlRunner` for raw SQL/stored procedures.
- `DbContext` — protected context created by the factory.
- `GetRepository<TRepository>(Func<TContext, TRepository>)` — cached repository factory.
- `SaveChanges`, `SaveChangesAsync`
- `DiscardChanges`
- `InTransaction`, `InTransactionAsync`
- `Dispose`

The unit of work owns and disposes its `DbContext`. Use it as a short-lived scope.

## Typical subclass

```csharp
public sealed class AppUnitOfWork(IDbContextFactory<AppDbContext> factory)
    : UnitOfWork<AppDbContext>(factory)
{
    public DefaultRepository<User> Users =>
        GetRepository(ctx => new DefaultRepository<User>(ctx));
}
```

`GetRepository` caches by repository type for the lifetime of the unit of work.

## SaveChanges

`SaveChanges`/`SaveChangesAsync` call EF Core `SaveChanges` and return `DbTransactionResult`.

- Success includes affected row count.
- Failure returns `ExceptionDbError`.
- Inside a transaction, affected rows are added to `TransactionContext`.
- Transient database errors inside transactions are rethrown so EF execution strategy can retry.

## DiscardChanges

- Outside a transaction: clears EF `ChangeTracker`.
- Inside a transaction: restores the `ChangeJournal` snapshot instead of clearing the tracker.

## Transactions

### Top-level transaction

When no current transaction exists:

1. EF `CreateExecutionStrategy()` is used.
2. A new database transaction is started.
3. A `TransactionContext` starts a `ChangeJournal`.
4. The action runs.
5. On success, the transaction commits.
6. On failure/abort, the transaction rolls back and the journal restores tracked state.

### Nested transaction

If the provider supports savepoints:

- A savepoint is created.
- Nested work can roll back independently.
- The savepoint is released afterward.

If savepoints are unsupported, nested calls participate in the ambient transaction without an independent rollback boundary.

### ActionState overloads

Use `Func<ActionState>` or `Func<Task<ActionState>>` for explicit commit/rollback:

```csharp
var result = uow.InTransaction(() =>
{
    users.Add(user);
    var save = uow.SaveChanges();
    return save.IsSuccess
        ? ActionState.Complete()
        : ActionState.Abort(save.Error);
});
```

Returning `ActionState.Abort(...)` rolls back without throwing.

## Transient errors and retries

- `ExceptionExtensions.HasTransientDbError` detects `DbException.IsTransient` and SQL Server deadlock `1205`.
- Top-level transactions run inside EF's execution strategy, allowing provider retry.
- Nested transient failures throw `TransactionTransientException` instead of being swallowed.
- Raw SQL inside a transaction also converts transient failures to `TransactionTransientException`.

## ChangeJournal rollback

`ChangeJournal` records:

- Entity attach/detach.
- Entity state changes.
- Property changes for `INotifyPropertyChanging` entities.
- Current and original property snapshots for other entities.
- Store-generated/key/foreign-key values.
- Navigation snapshots, including collection contents.

This lets failed transactions restore the in-memory object graph to its pre-transaction state.

## Caveats

- Keep unit-of-work lifetime short.
- Non-EF side effects inside retried transactions may execute more than once.
- Repositories are cached per unit of work; do not share a unit of work across unrelated long-running operations.
