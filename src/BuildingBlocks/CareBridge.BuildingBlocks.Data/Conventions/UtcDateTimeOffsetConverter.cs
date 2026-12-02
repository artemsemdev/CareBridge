using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CareBridge.BuildingBlocks.Data.Conventions;

/// <summary>
/// Converts every <see cref="DateTimeOffset"/> to UTC on its way to and from PostgreSQL. Npgsql maps
/// <see cref="DateTimeOffset"/> to <c>timestamptz</c>, which stores an instant without an offset, and refuses to
/// write a value whose offset is not zero. With this converter, <c>2026-12-02T10:00+02:00</c> is stored and
/// compared as <c>2026-12-02T08:00Z</c>, in saved rows and in query parameters alike, and always read back with
/// offset zero.
/// </summary>
public sealed class UtcDateTimeOffsetConverter()
    : ValueConverter<DateTimeOffset, DateTimeOffset>(value => value.ToUniversalTime(), value => value.ToUniversalTime());
