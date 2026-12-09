# Architecture and Project Structure

## Solution projects

| Project | Language | Role |
|---|---|---|
| `src/SharpDb/SharpDb.csproj` | C# | Core abstractions and utilities; package ID `SharpDb.Core` |
| `src/SharpDb.Cryptography/SharpDb.Cryptography.csproj` | C# | Hashing and AES helpers; package ID `SharpDb.Cryptography` |
| `src/SharpDb.EntityFrameworkCore/SharpDb.EntityFrameworkCore.csproj` | C# | EF Core integration; package ID `SharpDb.EntityFrameworkCore` |
| `tests/SharpDb.Tests` | F# | Core unit tests |
| `tests/SharpDb.Cryptography.Tests` | F# | Cryptography unit tests |
| `tests/SharpDb.EntityFrameworkCore.Tests` | F# | EF Core unit/integration-style tests |

The solution file is [SharpDb.sln](https://github.com/Razzoved/SharpDb/blob/main/SharpDb.sln). Central package versions live in [Directory.Packages.props](https://github.com/Razzoved/SharpDb/blob/main/Directory.Packages.props).

## Dependency direction

```text
SharpDb.EntityFrameworkCore
  ├── SharpDb.Core
  └── SharpDb.Cryptography

SharpDb.Core          no project dependencies
SharpDb.Cryptography  no project dependencies
```

This keeps provider-specific EF Core code out of the core package.

## Core design patterns

### Result objects

Database operations return structs implementing `IDbResult`:

- `DbQueryResult<T>` for queries.
- `DbExecResult` for non-query execution.
- `DbTransactionResult` for transactions and `SaveChanges`.

Errors are represented by `IDbError`, not thrown by default. Use `ThrowIfFailed()` when exception-style handling is preferred.

### Unit of work

`IUnitOfWork` abstracts saving, discarding, and transactional work. The EF Core implementation owns a `DbContext` created from `IDbContextFactory<TContext>`.

### Repository

`IRepository<TEntity>` exposes attach/detach/add/update/delete. `Repository<TEntity>` provides EF tracking behavior; `DefaultRepository<TEntity>` adds common query helpers.

### SQL runner

`ISqlRunner` defines provider-agnostic raw SQL operations. `SqlRunner` implements it over EF Core's `DatabaseFacade` and adds stored procedure methods.

### Change journal

During transactions, `TransactionContext` records EF change-tracker operations through `ChangeJournal`. On rollback, entity states, property values, generated values, and navigations are restored in memory in addition to rolling back the database transaction.

## EF Core integration layers

| Area | Files | Responsibility |
|---|---|---|
| Unit of work | `UnitOfWork.cs`, `TransactionContext.cs`, `ChangeJournal.cs` | Context lifetime, transactions, rollback, affected rows |
| Repositories | `Repositories/Repository.cs`, `Repositories/DefaultRepository.cs` | Entity tracking and common queries |
| Raw SQL | `SqlRunner.cs`, `Extensions/DatabaseFacadeExtensions.cs`, `Queries/AdoNetMethods.cs` | ADO.NET commands, parameters, stored procedures |
| Queryable results | `Extensions/QueryableExtensions*.cs` | `DbQueryResult`/`DbExecResult` wrappers for LINQ operators |
| Modeling | `Extensions/ModelBuilderExtensions.cs` | Dependency-aware configuration loading |
| Interceptors | `Interceptors/*.cs` | Audit timestamps/users and soft delete |
| Converters | `Converters/*.cs` | Data type and encryption mappings |

## Coding conventions

- Nullable reference types and implicit usings are enabled.
- Libraries target `net8.0` and `net10.0`.
- EF Core-specific code is isolated under `SharpDb.EntityFrameworkCore`.
- Public APIs use XML documentation comments.
- Tests are written in F# and use xUnit.
