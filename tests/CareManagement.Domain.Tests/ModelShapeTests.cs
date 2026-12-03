using System.Collections.ObjectModel;
using System.Reflection;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using CareManagement.Domain.Templates;
using CareManagement.Domain.Tests.Support;

namespace CareManagement.Domain.Tests;

/// <summary>
/// Checks the shape of the model by reflection: state changes only through the aggregates' methods, value objects
/// only through their factories, a closed error hierarchy, and PHI-free domain events.
/// </summary>
public sealed class ModelShapeTests
{
    private static readonly Assembly DomainAssembly = typeof(Case).Assembly;

    /// <summary>
    /// The aggregates, the entity, the value objects and the validated template types: everything whose state the
    /// domain guards.
    /// </summary>
    public static TheoryData<Type> GuardedTypes =>
    [
        typeof(Case),
        typeof(CarePlan),
        typeof(Milestone),
        typeof(PatientRef),
        typeof(DiagnosisCode),
        typeof(DischargeDate),
        typeof(Reason),
        typeof(TemplateRef),
        typeof(MilestoneDefinition),
        typeof(MilestoneSource),
        typeof(CarePlanTemplateCatalog),
        typeof(CarePlanTemplate),
        typeof(TemplateMilestone),
        typeof(CarePlanTemplateInstance),
    ];

    public static TheoryData<Type> DomainEventTypes =>
    [
        .. DomainAssembly.GetTypes().Where(type => type.IsClass && typeof(IDomainEvent).IsAssignableFrom(type)),
    ];

    [Fact]
    public void GuardedTypes_IncludeEveryAggregate()
    {
        var aggregates = DomainAssembly.GetTypes().Where(type => type.IsSubclassOf(typeof(AggregateRoot)));

        aggregates.ShouldBe([typeof(Case), typeof(CarePlan)], ignoreOrder: true);
    }

    [Theory]
    [MemberData(nameof(GuardedTypes))]
    public void GuardedType_HasNoPublicSetterOrField(Type type)
    {
        var writable = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod is { IsPublic: true })
            .Select(property => property.Name)
            .Concat(type.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(field => field.Name));

        writable.ShouldBeEmpty($"{type.Name} must change only through its own methods.");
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
        var plan = Synthetic.DraftPlan();

        plan.Milestones.ShouldBeOfType<ReadOnlyCollection<Milestone>>();
        plan.DomainEvents.ShouldBeOfType<ReadOnlyCollection<IDomainEvent>>();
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
    public void DomainEvent_CarriesIdentifiersCodesStatusesAndDatesOnly(Type eventType)
    {
        var offending = eventType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => !IsAllowedInEvent(property))
            .Select(property => $"{property.Name} ({property.PropertyType.Name})");

        offending.ShouldBeEmpty($"{eventType.Name} must stay PHI-free: ids, codes, statuses and dates only, no free text.");
    }

    private static bool IsAllowedInEvent(PropertyInfo property)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        return type.IsEnum
            || type == typeof(Guid)
            || type == typeof(DateTimeOffset)
            || type == typeof(DateOnly)
            || type == typeof(int)
            || type == typeof(PatientRef)
            || type == typeof(MilestoneSource)
            || (type == typeof(string) && property.Name.EndsWith("Code", StringComparison.Ordinal));
    }
}
