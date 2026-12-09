# Data Types

Namespace: `SharpDb.Entities.DataTypes`

These structs model SQL Server-oriented CLR values with comparison, equality, and implicit conversions.

## DbDateTime

Represents `datetime`.

- Range: `1753-01-01` through `9999-12-31 23:59:59`.
- Stores `DateTimeOffset Value`.
- Implicit conversions to/from `DateTime` and `DateTimeOffset`.
- Out-of-range values are clamped to min/max.

## DbSmallDateTime

Represents `smalldatetime`.

- Range: `1900-01-01` through `2079-06-06 23:59:59`.
- Stores `DateTimeOffset Value`.
- Implicit conversions to/from `DateTime` and `DateTimeOffset`.
- Out-of-range values are clamped.

## DbMoney

Represents `money`-like decimal values.

- Stores `decimal Value`.
- Constructors accept `long`, `double`, or `decimal`.
- Implicit conversions to/from numeric types and `decimal`.
- No explicit range enforcement in the type itself.

## DbSmallMoney

Represents `smallmoney`.

- Range: `-214748.3648` through `214748.3647`.
- Stores `decimal Value`.
- Constructors accept `long`, `double`, or `decimal`.
- Out-of-range values throw `ArgumentOutOfRangeException`.

## EF Core converters

Namespace: `SharpDb.EntityFrameworkCore.Converters`

| Converter | Model → Provider |
|---|---|
| `DbDateTimeConverter` | `DbDateTime` → `DateTime` |
| `DbDateTimeToOffsetConverter` | `DbDateTime` → `DateTimeOffset` |
| `NullableDbDateTimeConverter` | `DbDateTime?` → `DateTime?` |
| `NullableDbDateTimeToOffsetConverter` | `DbDateTime?` → `DateTimeOffset?` |
| `DbSmallDateTimeConverter` | `DbSmallDateTime` → `DateTime` |
| `DbSmallDateTimeToOffsetConverter` | `DbSmallDateTime` → `DateTimeOffset` |
| `NullableDbSmallDateTimeConverter` | `DbSmallDateTime?` → `DateTime?` |
| `NullableDbSmallDateTimeToOffsetConverter` | `DbSmallDateTime?` → `DateTimeOffset?` |
| `DbMoneyConverter` | `DbMoney` → `decimal`, precision 19 scale 4 |
| `NullableDbMoneyConverter` | `DbMoney?` → `decimal?`, precision 19 scale 4 |
| `DbSmallMoneyConverter` | `DbSmallMoney` → `decimal`, precision 10 scale 4 |
| `NullableDbSmallMoneyConverter` | `DbSmallMoney?` → `decimal?`, precision 10 scale 4 |

Example:

```csharp
modelBuilder.Entity<Order>(b =>
{
    b.Property(o => o.Total).HasConversion(new DbMoneyConverter());
});
```
