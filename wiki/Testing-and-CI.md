# Testing and CI

## Test projects

| Project | Target | Framework | Coverage |
|---|---|---|---|
| `tests/SharpDb.Tests` | `net8.0` | F#, xUnit | Core contracts, utilities, data types, exceptions |
| `tests/SharpDb.Cryptography.Tests` | `net8.0` | F#, xUnit | Hash and AES helpers |
| `tests/SharpDb.EntityFrameworkCore.Tests` | `net8.0` | F#, xUnit | UoW, repositories, SQL, interceptors, converters, change journal |

EF Core tests use:

- `Microsoft.EntityFrameworkCore.InMemory`
- `Microsoft.EntityFrameworkCore.Sqlite`
- `Microsoft.EntityFrameworkCore.SqlServer`
- `coverlet.collector`
- `Microsoft.NET.Test.Sdk`
- `xunit`, `xunit.runner.visualstudio`

## Commands

Restore:

```bash
dotnet restore
```

Build:

```bash
dotnet build --configuration Release
```

Test:

```bash
dotnet test --no-restore --verbosity normal --filter "Category!=LocalDB"
```

Run one project:

```bash
dotnet test tests/SharpDb.Tests/SharpDb.Tests.fsproj
```

## CI workflows

### Test workflow

[.github/workflows/test.yml](https://github.com/Razzoved/SharpDb/blob/main/.github/workflows/test.yml)

- Triggers on pushes/PRs to `main` for `**.cs` and `**.csproj` changes only — F#-only changes (`.fs`, `.fsproj`) do **not** trigger this workflow. If you modify only test code, CI will not run; consider adding `**.fs`/`**.fsproj` to the path filters.
- Uses .NET SDK `8.0.416`.
- Runs on `ubuntu-latest` and `windows-latest`.
- Steps: checkout → setup .NET → restore → Release build → test excluding `Category=LocalDB`.

### Publish workflow

[.github/workflows/publish.yml](https://github.com/Razzoved/SharpDb/blob/main/.github/workflows/publish.yml)

- Triggers on GitHub release `published`.
- Uses .NET `8.0.x` and `10.0.x`.
- Builds Release, packs to `./nupkg`, logs into NuGet via OIDC, pushes with `--skip-duplicate`.

## Test focus areas

- Transaction commit/rollback, nested transactions, `ActionState`, affected rows.
- Change journal restore for normal and `INotifyPropertyChanging` entities.
- Repository attach/detach/add/update/delete.
- Raw SQL result semantics and cancellation.
- Queryable result wrappers.
- Model configuration dependency ordering.
- Interceptors for audit fields and soft delete.
- Data type and encryption converters.
- Cryptography hash/encrypt/decrypt round trips.
