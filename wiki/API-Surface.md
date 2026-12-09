# API Surface

Quick index of public types by namespace.

## SharpDb

### Contracts

- `IUnitOfWork`
- `IUnitOfWorkFactory<T>`
- `IRepository`
- `IRepository<TEntity>`
- `ISqlRunner`
- `IChangeJournal`

### Results and errors

- `IDbResult`
- `DbExecResult`
- `DbQueryResult<T>`
- `DbTransactionResult`
- `IDbError`
- `NoDbError`
- `StringDbError`
- `ExceptionDbError`
- `ActionState`

### Exceptions

- `TransactionRollbackException`
- `TransactionTransientException`

### Utilities

- `DbConnectionInfo`
- `DbParameter`
- `DbDataReaderExtensions`
- `ExceptionExtensions`
- `FormattableStringExtensions`
- `StringExtensions`

### SharpDb.Entities

- `IUser`

### SharpDb.Services

- `IDateTimeService`
- `IUserService`

### SharpDb.Services.Impl

- `LocalDateTimeService`
- `UtcDateTimeService`
- `ContextBasedUserService`
- `ContextBasedUserService.UserContext`

## SharpDb.Entities.DataTypes

- `DbDateTime`
- `DbSmallDateTime`
- `DbMoney`
- `DbSmallMoney`

## SharpDb.Cryptography

- `Hash`
- `AesEncryption`

## SharpDb.EntityFrameworkCore

### Core

- `UnitOfWork<TContext>`
- `SqlRunner`
- `DatabaseFacadeExtensions`
- `ModelBuilderExtensions`
- `QueryableExtensions`

### Repositories

- `Repository<TEntity>`
- `DefaultRepository<TEntity>`

### Entities

- `Entity`
- `Entity<TKey>`
- `ISoftDelete`
- `ITrackSaveTime`
- `ITrackUserC`
- `ITrackUserD`
- `ITrackUserU`

### Interceptors

- `SoftDeleteInterceptor`
- `TrackSaveTimeInterceptor`
- `TrackSaveUserInterceptor`

### Comparers

- `CollectionByValuesValueComparer<T>`

### Converters

- `DbDateTimeConverter`
- `DbDateTimeToOffsetConverter`
- `NullableDbDateTimeConverter`
- `NullableDbDateTimeToOffsetConverter`
- `DbSmallDateTimeConverter`
- `DbSmallDateTimeToOffsetConverter`
- `NullableDbSmallDateTimeConverter`
- `NullableDbSmallDateTimeToOffsetConverter`
- `DbMoneyConverter`
- `NullableDbMoneyConverter`
- `DbSmallMoneyConverter`
- `NullableDbSmallMoneyConverter`
- `PlaintextToBase64AesEncryptConverter`
- `Base64ToBase64AesEncryptConverter`
- `BinaryToBase64AesEncryptConverter`
- `BinaryToBinaryAesEncryptConverter<TModel,TProvider>`

## Internal implementation types

Not public API, but important to behavior:

- `TransactionContext`
- `ChangeJournal`
- `AdoNetMethods`
