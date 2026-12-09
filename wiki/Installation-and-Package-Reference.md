# Installation and Package Reference

## Target frameworks

All shipping libraries target:

- `net8.0`
- `net10.0`

Tests currently target `net8.0`.

## NuGet packages

| Package ID | Assembly/project | Use when |
|---|---|---|
| `SharpDb.Core` | `src/SharpDb` | You need contracts, result types, SQL parameters, data types, or provider-agnostic helpers. |
| `SharpDb.Cryptography` | `src/SharpDb.Cryptography` | You need hashing or deterministic AES helpers. |
| `SharpDb.EntityFrameworkCore` | `src/SharpDb.EntityFrameworkCore` | You use EF Core and want unit of work, repositories, raw SQL, interceptors, or converters. |

`SharpDb.EntityFrameworkCore` references both `SharpDb.Core` and `SharpDb.Cryptography`, so installing it pulls the full stack.

## Package references

Core only:

```xml
<PackageReference Include="SharpDb.Core" Version="9.0.2" />
```

EF Core integration:

```xml
<PackageReference Include="SharpDb.EntityFrameworkCore" Version="9.0.3" />
```

Cryptography only:

```xml
<PackageReference Include="SharpDb.Cryptography" Version="9.0.2" />
```

Use the latest published version; the versions above are examples and may be outdated.

## Project references

For local development, reference projects directly:

```xml
<ProjectReference Include="..\src\SharpDb.EntityFrameworkCore\SharpDb.EntityFrameworkCore.csproj" />
```

## Getting started with EF Core

Register your `DbContext` factory and a `UnitOfWork` subclass in DI:

```csharp
builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseSqlServer(connectionString));

builder.Services.AddScoped<AppUnitOfWork>();
```

```csharp
public sealed class AppUnitOfWork(IDbContextFactory<AppDbContext> factory)
    : UnitOfWork<AppDbContext>(factory)
{
    public DefaultRepository<User> Users =>
        GetRepository(ctx => new DefaultRepository<User>(ctx));
}
```

Then resolve the unit of work per operation:

```csharp
var result = await uow.Users.GetListAsync(q => q.Where(u => u.IsActive));
if (result.IsSuccess) { /* use result.Data */ }
```

See [EF Core Unit of Work](EntityFrameworkCore-UnitOfWork) for transactions and [EF Core Raw SQL](EntityFrameworkCore-Raw-SQL) for `uow.Sql`.

## EF Core provider requirements

`SharpDb.EntityFrameworkCore` depends on:

- `Microsoft.EntityFrameworkCore`
- `Microsoft.EntityFrameworkCore.Relational`

You still need to add the provider package for your database, for example:

```xml
<PackageReference Include="Microsoft.EntityFrameworkCore.SqlServer" />
<PackageReference Include="Microsoft.EntityFrameworkCore.Sqlite" />
<PackageReference Include="Microsoft.EntityFrameworkCore.InMemory" />
```

Package versions are centrally managed in [Directory.Packages.props](https://github.com/Razzoved/SharpDb/blob/main/Directory.Packages.props).

## Publishing

Packages are generated on build (`GeneratePackageOnBuild=true`) and include README, license, symbols (`snupkg`), and source-link-friendly metadata.

The [publish workflow](https://github.com/Razzoved/SharpDb/blob/main/.github/workflows/publish.yml) runs on GitHub releases, builds Release, packs to `./nupkg`, and pushes to NuGet.org with OIDC trusted publishing.
