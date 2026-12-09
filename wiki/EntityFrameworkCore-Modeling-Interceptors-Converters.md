# EF Core Modeling, Interceptors, and Converters

Namespace: `SharpDb.EntityFrameworkCore`

## ModelBuilder extensions

`ApplyConfigurationsFromAssemblyWithDependencyResolution` is a dependency-aware alternative to EF Core `ApplyConfigurationsFromAssembly`.

```csharp
modelBuilder.ApplyConfigurationsFromAssemblyWithDependencyResolution(
    typeof(AppDbContext).Assembly,
    predicate: null);
```

Behavior:

- Finds public parameterless `IEntityTypeConfiguration<T>` classes.
- Builds a dependency graph from entity property types.
- Uses Tarjan SCC + topological ordering to apply configurations after their dependencies.
- Retries failed configurations at the end.
- Applies heuristic ordering for keyless/view/item types.
- Requires unreferenced-code annotation because it uses reflection.

## Entity base classes

Namespace: `SharpDb.EntityFrameworkCore.Entities`

`Entity` provides:

- `PropertyChanging` / `PropertyChanged` events.
- `SetProperty` helpers with optional custom equality comparer.
- Optional callback wiring for `INotifyPropertyChanging`/`INotifyPropertyChanged`.

`Entity<TKey>` adds:

```csharp
[Key]
public virtual TKey Id { get; set; }
```

## Audit interfaces

| Interface | Properties | Purpose |
|---|---|---|
| `ITrackSaveTime` | `CreatedAt`, `UpdatedAt` | Creation/update timestamps |
| `ITrackUserC` | `CreatedByUser` | Creator audit |
| `ITrackUserU` | `UpdatedByUser` | Last updater audit |
| `ITrackUserD` | `DeletedByUser`, extends `ISoftDelete` | Deleter audit |
| `ISoftDelete` | `DeletedAt`, `IsDeleted` | Soft-delete marker |

`IUser` comes from `SharpDb.Entities` and requires `GetId()`/`GetDisplayName()`.

## Interceptors

All are `SaveChangesInterceptor` implementations.

### TrackSaveTimeInterceptor

Requires `IDateTimeService`.

- `Added` → sets `CreatedAt`.
- `Modified` → sets `UpdatedAt`.

### TrackSaveUserInterceptor

Requires `IUserService`.

- `Added` → sets `CreatedByUser` if null.
- `Modified` → sets `UpdatedByUser`.
- `Deleted` or soft-deleted modified → sets `DeletedByUser` if null.
- Restores `DeletedByUser` to null when appropriate.

### SoftDeleteInterceptor

Requires `IDateTimeService`.

- `Deleted` entities implementing `ISoftDelete` get `DeletedAt` and become `Modified`.
- Prevents clearing an already-set `DeletedAt` during normal updates.
- Restores original `DeletedAt` semantics on modified entities.

Register interceptors on `DbContextOptionsBuilder`:

```csharp
options.AddInterceptors(
    new TrackSaveTimeInterceptor(dateTimeService),
    new TrackSaveUserInterceptor(userService),
    new SoftDeleteInterceptor(dateTimeService));
```

## Comparers

`CollectionByValuesValueComparer<T>` compares `ICollection<T>` by item values rather than reference.

Use for EF properties where the collection instance may stay the same while contents change.

```csharp
b.Property(e => e.Tags)
    .HasConversion(
        v => string.Join(',', v),
        v => v.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList())
    .Metadata.SetValueComparer(new CollectionByValuesValueComparer<string>());
```

## Converters

### Data type converters

See [Data Types](Data-Types) for `DbDateTime`, `DbSmallDateTime`, `DbMoney`, and `DbSmallMoney` converters.

### Encryption converters

Namespace: `SharpDb.EntityFrameworkCore.Converters`

| Converter | Model → Provider | Notes |
|---|---|---|
| `PlaintextToBase64AesEncryptConverter` | `string` → Base64 AES string | UTF-8 by default; optional `Encoding` |
| `Base64ToBase64AesEncryptConverter` | Base64 string → Base64 AES string | Input is decoded before encryption |
| `BinaryToBase64AesEncryptConverter` | `byte[]` → Base64 AES string | Binary payload to text column |
| `BinaryToBinaryAesEncryptConverter<TModel,TProvider>` | byte collection → byte collection | Generic collection mapping |

All require a `byte[] secret` key.

Example:

```csharp
b.Property(u => u.Secret)
    .HasConversion(new PlaintextToBase64AesEncryptConverter(secret));
```

See [Cryptography](Cryptography) for algorithm details and security caveats.
