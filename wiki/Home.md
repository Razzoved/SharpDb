# SharpDb Wiki

SharpDb is a .NET database utility suite for applications that need a lightweight abstraction over Entity Framework Core and ADO.NET-style SQL execution.

## Packages

| Package | Purpose | Dependencies |
|---|---|---|
| `SharpDb.Core` | Provider-agnostic contracts, results, errors, SQL parameters, data types, services | None |
| `SharpDb.Cryptography` | Hashing and deterministic AES helpers used by EF converters | None |
| `SharpDb.EntityFrameworkCore` | EF Core unit of work, repositories, raw SQL runner, query/result extensions, interceptors, converters | `SharpDb.Core`, `SharpDb.Cryptography`, EF Core |

## Main features

- **Unit of work** with sync/async transactions, nested transaction support, savepoints, retries for transient errors, and change-tracker rollback.
- **Repository abstraction** with attach/detach/add/update/delete semantics and a ready-to-use `DefaultRepository<TEntity>`.
- **Result objects** (`DbQueryResult<T>`, `DbExecResult`, `DbTransactionResult`) instead of exception-first APIs.
- **Raw SQL and stored procedure execution** through `SqlRunner` and `DatabaseFacade` extensions.
- **Queryable result extensions** for common EF Core operators, including async variants and `ExecuteUpdate`/`ExecuteDelete`.
- **Audit and soft-delete support** through entity interfaces and EF Core interceptors.
- **SQL Server-oriented data types and converters** for `datetime`, `smalldatetime`, `money`, and `smallmoney`.
- **Deterministic AES converters** for encrypted EF Core properties.

## Repository layout

```text
src/
  SharpDb/                         Core contracts and utilities
  SharpDb.Cryptography/            Hashing and AES helpers
  SharpDb.EntityFrameworkCore/     EF Core integration

tests/
  SharpDb.Tests/                   Core tests, F# + xUnit
  SharpDb.Cryptography.Tests/      Cryptography tests, F# + xUnit
  SharpDb.EntityFrameworkCore.Tests/ EF Core tests, F# + xUnit
```

## Quick start

```bash
dotnet restore
dotnet build --configuration Release
dotnet test --no-restore --verbosity normal --filter "Category!=LocalDB"
```

## Wiki pages

- [Installation and Package Reference](Installation-and-Package-Reference)
- [Architecture and Project Structure](Architecture-and-Project-Structure)
- [Core Contracts and Results](Core-Contracts-and-Results)
- [Core Utilities](Core-Utilities)
- [Data Types](Data-Types)
- [EF Core Unit of Work](EntityFrameworkCore-UnitOfWork)
- [EF Core Repositories and Queryable Results](EntityFrameworkCore-Repositories-and-Queries)
- [EF Core Raw SQL](EntityFrameworkCore-Raw-SQL)
- [EF Core Modeling, Interceptors, and Converters](EntityFrameworkCore-Modeling-Interceptors-Converters)
- [Cryptography](Cryptography)
- [Testing and CI](Testing-and-CI)
- [API Surface](API-Surface)

## License

MIT. See [LICENSE](https://github.com/Razzoved/SharpDb/blob/main/LICENSE).
