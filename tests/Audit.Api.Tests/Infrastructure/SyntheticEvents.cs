using System.Reflection;
using CareBridge.BuildingBlocks.Contracts;

namespace Audit.Api.Tests.Infrastructure;

/// <summary>
/// Synthetic integration events of any contract type (ADR-010): built through the record's constructor, with fresh
/// identifiers, the given case, the given actor in a <c>*ByUserId</c> field, fixed instants, the first value of an enum and
/// empty lists. Lets one test cover every audited event type, including the ones a future context adds.
/// </summary>
public static class SyntheticEvents
{
    /// <summary>A fixed instant for every time field: the audit record's own times come from elsewhere.</summary>
    public static readonly DateTimeOffset Instant = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    /// <summary>Creates an event of a contract type.</summary>
    /// <param name="type">The event type.</param>
    /// <param name="caseId">The case, for every <c>caseId</c> field.</param>
    /// <param name="actorId">The user, for every <c>*ByUserId</c> field; a fresh id when <see langword="null"/>.</param>
    /// <returns>The event and the id of the aggregate it is about.</returns>
    public static IIntegrationEvent Create(Type type, Guid caseId, Guid? actorId = null)
    {
        ArgumentNullException.ThrowIfNull(type);

        var constructor = type.GetConstructors().OrderByDescending(candidate => candidate.GetParameters().Length).First();
        var arguments = constructor.GetParameters().Select(parameter => ValueFor(parameter, caseId, actorId)).ToArray();
        return (IIntegrationEvent)constructor.Invoke(arguments);
    }

    /// <summary>Creates an event of a contract type.</summary>
    /// <typeparam name="TEvent">The event type.</typeparam>
    /// <param name="caseId">The case.</param>
    /// <param name="actorId">The user, for every <c>*ByUserId</c> field.</param>
    /// <returns>The event.</returns>
    public static TEvent Create<TEvent>(Guid caseId, Guid? actorId = null)
        where TEvent : IIntegrationEvent =>
        (TEvent)Create(typeof(TEvent), caseId, actorId);

    private static object? ValueFor(ParameterInfo parameter, Guid caseId, Guid? actorId)
    {
        var name = parameter.Name ?? string.Empty;
        var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;

        if (type == typeof(Guid))
        {
            return name switch
            {
                _ when name.Equals("caseId", StringComparison.OrdinalIgnoreCase) => caseId,
                _ when name.EndsWith("ByUserId", StringComparison.Ordinal) => actorId ?? Guid.CreateVersion7(),
                _ => Guid.CreateVersion7(),
            };
        }

        if (type == typeof(string))
        {
            return "synthetic." + name.ToLowerInvariant();
        }

        if (type == typeof(DateTimeOffset))
        {
            return Instant;
        }

        if (type == typeof(DateOnly))
        {
            return DateOnly.FromDateTime(Instant.UtcDateTime);
        }

        if (type == typeof(int) || type == typeof(long) || type == typeof(decimal) || type == typeof(double))
        {
            return Convert.ChangeType(1, type, System.Globalization.CultureInfo.InvariantCulture);
        }

        if (type == typeof(bool))
        {
            return false;
        }

        if (type.IsEnum)
        {
            return Enum.GetValues(type).GetValue(0);
        }

        if (type.IsGenericType && type.GetGenericArguments() is [var element]
            && type.IsAssignableFrom(element.MakeArrayType()))
        {
            return Array.CreateInstance(element, 0);
        }

        return parameter.HasDefaultValue
            ? parameter.DefaultValue
            : throw new NotSupportedException($"No synthetic value for {parameter.Member.DeclaringType?.Name}.{name} ({parameter.ParameterType.Name}).");
    }
}
