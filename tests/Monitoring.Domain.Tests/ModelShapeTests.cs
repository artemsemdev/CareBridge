using System.Collections.ObjectModel;
using System.Reflection;
using Monitoring.Domain.Alerts;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;
using Monitoring.Domain.Rules;
using Monitoring.Domain.Tests.Support;

namespace Monitoring.Domain.Tests;

/// <summary>
/// Checks the shape of the model by reflection: state set only by the aggregate's factory, value objects only through
/// their factories, a closed error hierarchy, and PHI-free domain events.
/// </summary>
public sealed class ModelShapeTests
{
    private static readonly Assembly DomainAssembly = typeof(Observation).Assembly;

    /// <summary>
    /// The aggregate, the value objects, and the rules and their hits: everything whose state the domain guards. Rules
    /// are built only by the catalog's loader, hits only by the rules, alerts only by their factories.
    /// </summary>
    public static TheoryData<Type> GuardedTypes =>
    [
        typeof(Observation),
        typeof(ObservationType),
        typeof(Measurement),
        typeof(EffectiveTime),
        typeof(RuleCatalog),
        typeof(RuleReference),
        typeof(ThresholdRule),
        typeof(ThresholdBand),
        typeof(TrendRule),
        typeof(TrendCriterion),
        typeof(RuleHit),
        typeof(RuleEvidence),
        typeof(Alert),
        typeof(ResolutionNote),
    ];

    public static TheoryData<Type> DomainEventTypes =>
    [
        .. DomainAssembly.GetTypes().Where(type => type.IsClass && typeof(IDomainEvent).IsAssignableFrom(type)),
    ];

    [Fact]
    public void GuardedTypes_IncludeEveryAggregate()
    {
        var aggregates = DomainAssembly.GetTypes().Where(type => type.IsSubclassOf(typeof(AggregateRoot)));

        aggregates.ShouldBe([typeof(Observation), typeof(Alert)], ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(GuardedTypes))]
    public void GuardedType_HasNoPublicSetterOrField(Type type)
    {
        var writable = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod is { IsPublic: true })
            .Select(property => property.Name)
            .Concat(type.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(field => field.Name));

        writable.ShouldBeEmpty($"{type.Name} must not change after it is created.");
    }

    [Theory]
    [MemberData(nameof(GuardedTypes))]
    public void GuardedType_HasNoPublicConstructor(Type type)
    {
        type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .ShouldBeEmpty($"{type.Name} is created through its factory method, which enforces its invariants.");
    }

    [Fact]
    public void AggregateCollections_AreReadOnly()
    {
        var observation = Observation.Record(Synthetic.CaseId, Synthetic.HeartRate72, Synthetic.AnHourAgo, ObservationSource.Manual, Synthetic.Now)
            .ShouldSucceed();

        observation.DomainEvents.ShouldBeOfType<ReadOnlyCollection<IDomainEvent>>();
    }

    [Fact]
    public void DomainError_IsAClosedHierarchy()
    {
        var kinds = typeof(DomainError).GetNestedTypes().Where(type => type.IsSubclassOf(typeof(DomainError))).ToList();
        var subclasses = DomainAssembly.GetTypes().Where(type => type.IsSubclassOf(typeof(DomainError)));

        typeof(DomainError).GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes)!
            .IsPrivate.ShouldBeTrue();
        kinds.ShouldAllBe(type => type.IsSealed);
        subclasses.ShouldBe(kinds, ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(DomainEventTypes))]
    public void DomainEvent_CarriesIdentifiersCodesAndInstantsOnly(Type eventType)
    {
        var offending = eventType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => !IsAllowedInEvent(property))
            .Select(property => $"{property.Name} ({property.PropertyType.Name})");

        offending.ShouldBeEmpty($"{eventType.Name} must stay PHI-free: ids, codes and instants only, never the reading.");
    }

    private static bool IsAllowedInEvent(PropertyInfo property)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        return type.IsEnum
            || type == typeof(Guid)
            || type == typeof(DateTimeOffset)
            || (type == typeof(string) && property.Name.EndsWith("Code", StringComparison.Ordinal));
    }
}
