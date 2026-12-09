# EF Core Raw SQL

Namespaces: `SharpDb.EntityFrameworkCore`, `SharpDb.EntityFrameworkCore.Queries`

## SqlRunner

`UnitOfWork.Sql` returns a concrete `SqlRunner` backed by EF Core `DatabaseFacade`.

```csharp
public sealed class SqlRunner : ISqlRunner
```

Capabilities:

- `GetConnectionInfo()`
- `SingleAsync`, `RawSingleAsync`
- `FirstOrDefaultAsync`, `RawFirstOrDefaultAsync`
- `ManyAsync`, `RawManyAsync`
- `ExecuteAsync`, `RawExecuteAsync`
- `StoredProcedureSingleAsync`
- `StoredProcedureFirstOrDefaultAsync`
- `StoredProcedureManyAsync`
- `StoredProcedureExecuteAsync`

`ISqlRunner` covers the non-stored-procedure subset.

## FormattableString vs Raw

Interpolated SQL is converted to parameters:

```csharp
var result = await uow.Sql.ManyAsync(
    $"SELECT Id, Name FROM Users WHERE TenantId = {tenantId}",
    reader => new User(reader.GetValue<int>("Id"), reader.GetValue<string>("Name")));
```

Raw methods accept explicit SQL and `DbParameter[]`:

```csharp
var result = await uow.Sql.RawManyAsync<User>(
    "SELECT Id, Name FROM Users WHERE TenantId = @tenantId",
    CancellationToken.None,
    new DbParameter("tenantId", tenantId),
    reader => new User(reader.GetValue<int>("Id"), reader.GetValue<string>("Name")));
```

`FormattableStringExtensions` maps holes to `@p0`, `@p1`, etc.

## DatabaseFacade extensions

The same operations are available directly on `DbContext.Database`:

- `SqlSingleAsync`, `SqlFirstOrDefaultAsync`, `SqlManyAsync`, `SqlExecuteAsync`
- `RawSqlSingleAsync`, `RawSqlFirstOrDefaultAsync`, `RawSqlManyAsync`, `RawSqlExecuteAsync`
- `StoredProcedureSingleAsync`, `StoredProcedureFirstOrDefaultAsync`, `StoredProcedureManyAsync`, `StoredProcedureExecuteAsync`

Example:

```csharp
var result = await context.Database.SqlManyAsync(
    $"SELECT TOP 10 * FROM Users WHERE CreatedAt > {since}",
    MapUser);
```

## Command behavior

`AdoNetMethods` creates a `DbCommand` that:

- Uses the current EF transaction when present.
- Otherwise uses EF execution strategy for retries.
- Opens the connection if needed.
- Adds `DbParameter` values, converting null to `DBNull`.
- Supports `CancellationToken`.

Timeouts are static properties on `DatabaseFacadeExtensions`:

```csharp
DatabaseFacadeExtensions.SqlQueryCommandTimeout = 120;
DatabaseFacadeExtensions.SqlExecuteCommandTimeout = 120;
DatabaseFacadeExtensions.SqlStoredProcedureTimeout = 120;
```

Timeouts are seconds; non-positive values fall back to 120 in the core command path.

## Result semantics

- `Single*` fails with `StringDbError` on zero or multiple rows.
- `FirstOrDefault*` returns default data on zero rows and first row otherwise.
- `Many*` returns `IReadOnlyList<T>`.
- `Execute*` returns `DbExecResult` with affected rows.
- Stored procedure methods use `CommandType.StoredProcedure`.

## Transactions and affected rows

Inside a SharpDb transaction:

- Commands participate in `Database.CurrentTransaction`.
- `RecordsAffected`/non-query row counts are added to `TransactionContext.AffectedRows`.
- Transient failures throw `TransactionTransientException`.

Outside a transaction, EF execution strategy handles retries.

## Connection info

`SqlRunner.GetConnectionInfo()` parses the EF connection string into `DbConnectionInfo` (`ServerName`, `DatabaseName`, `TablePrefix`).
