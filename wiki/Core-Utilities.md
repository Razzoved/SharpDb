# Core Utilities

Namespace: `SharpDb`

## DbConnectionInfo

`DbConnectionInfo.FromConnectionString` parses common SQL Server connection-string keys case-insensitively.

Recognized synonyms:

- Server: `Data Source`, `Server`, `Address`
- Database: `Initial Catalog`, `Database`

Properties:

- `ServerName`
- `DatabaseName`
- `TablePrefix`

`TablePrefix` is SQL Server-style, for example:

```text
[MyServer].[MyDb].[dbo].
```

Missing server/database parts are omitted.

## DbParameter

`DbParameter` is a lightweight name/value pair for raw SQL methods.

```csharp
var p = new DbParameter("userId", 42);
// or via tuple conversion
DbParameter p2 = ("userId", 42);
```

Rules:

- Leading `@` is stripped.
- Empty names throw `ArgumentException`.
- `ToString()` renders diagnostic text like `@name = value`; do not use it to build executable SQL.

## FormattableStringExtensions

Converts interpolated SQL into command text and parameters:

```csharp
FormattableString sql = $"SELECT * FROM Users WHERE Id = {id}";

string text = sql.GetSqlCommandText();       // ... WHERE Id = @p0
DbParameter[] ps = sql.GetSqlCommandParameters();
```

Only simple `{0}`-style holes are converted; other braces are preserved.

## StringExtensions.GetSingleQuery

Extracts one tagged SQL statement from a larger SQL script.

```csharp
ReadOnlySpan<char> query = sqlText.GetSingleQuery("-- @query:users");
ReadOnlySpan<char> checkedQuery = sqlText.GetSingleQuery("-- @query:users", "@userId");
```

The parser understands:

- Single-quoted strings and escaped `''`.
- `--` line comments.
- `/* ... */` block comments.
- Semicolon termination.

The overload with `requiredParameter` fails if the parameter is absent or only appears inside comments.

## DbDataReaderExtensions

Helpers for reading `DbDataReader` columns by name:

- `GetValue<T>(fieldName)`
- `GetNullableValue<T>(fieldName)`
- `GetNullableString(fieldName)`
- `GetValueOrDefault<T>(fieldName, defaultValue)`

Behavior:

- Column lookup is case-insensitive.
- Missing columns throw `ArgumentOutOfRangeException` except `GetValueOrDefault`, which returns the fallback.
- `DBNull` throws for non-nullable `GetValue<T>`, returns null/default for nullable variants.
- Conversions are intentionally limited to safe/common CLR conversions; unsupported conversions throw `InvalidCastException`.

Supported conversion families include strings, GUIDs, booleans, numeric types, `DateTime`, `DateTimeOffset`, `DateOnly`, and `TimeOnly`.

## Services

Namespaces: `SharpDb.Services` (interfaces) and `SharpDb.Services.Impl` (implementations). `IUser` lives in `SharpDb.Entities`.

### IDateTimeService

```csharp
public interface IDateTimeService
{
    DateTimeOffset Now { get; }
    DateTimeOffset Today { get; }
}
```

Implementations:

- `UtcDateTimeService`
- `LocalDateTimeService`

Used by audit interceptors.

### IUserService

```csharp
public interface IUserService
{
    IUser? GetCurrentUser();
    object? GetCurrentUserId();
    string? GetCurrentUserDisplayName();
}
```

`ContextBasedUserService` reads from `ContextBasedUserService.UserContext`, an `AsyncLocal`-backed scope:

```csharp
using var ctx = new ContextBasedUserService.UserContext(currentUser);
```

`IUser` requires `GetId()` and `GetDisplayName()`.
