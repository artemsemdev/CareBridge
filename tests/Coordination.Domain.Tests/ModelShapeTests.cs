using System.Collections.ObjectModel;
using System.Reflection;
using Coordination.Domain.Appointments;
using Coordination.Domain.CareTasks;
using Coordination.Domain.Common;
using Coordination.Domain.Tests.Support;

namespace Coordination.Domain.Tests;

/// <summary>
/// Checks the shape of the model by reflection: state set only by the aggregate's methods, a closed error hierarchy, and
/// PHI-free domain events.
/// </summary>
public sealed class ModelShapeTests
{
    private static readonly Assembly DomainAssembly = typeof(CareTask).Assembly;

    public static TheoryData<Type> DomainEventTypes =>
    [
        .. DomainAssembly.GetTypes().Where(type => type.IsClass && typeof(IDomainEvent).IsAssignableFrom(type)),
    ];

    [Fact]
    public void CareTaskAndAppointment_AreTheAggregates() =>
        DomainAssembly.GetTypes().Where(type => type.IsSubclassOf(typeof(AggregateRoot)))
            .ShouldBe([typeof(Appointment), typeof(CareTask)], ignoreOrder: true);

    [Theory]
    [InlineData(typeof(CareTask))]
    [InlineData(typeof(Appointment))]
    public void Aggregate_HasNoPublicSetterFieldOrConstructor(Type type)
    {
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.SetMethod is { IsPublic: true })
            .ShouldBeEmpty("an aggregate changes only through its methods");
        type.GetFields(BindingFlags.Public | BindingFlags.Instance).ShouldBeEmpty();
        type.GetConstructors(BindingFlags.Public | BindingFlags.Instance).ShouldBeEmpty("an aggregate is created through its factories");
    }

    [Fact]
    public void DomainEvents_AreReadOnly() =>
        Synthetic.OpenTask().DomainEvents.ShouldBeOfType<ReadOnlyCollection<IDomainEvent>>();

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
    public void DomainEvent_CarriesNoFreeText(Type eventType)
    {
        // The assignee is a subject, not free text; the API maps it to a user id before it leaves the context.
        var offending = eventType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => !IsAllowedInEvent(property))
            .Select(property => $"{property.Name} ({property.PropertyType.Name})");

        offending.ShouldBeEmpty($"{eventType.Name} must carry ids, statuses, subjects and instants only, never a title or description.");
    }

    private static bool IsAllowedInEvent(PropertyInfo property)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        return type.IsEnum
            || type == typeof(Guid)
            || type == typeof(DateTimeOffset)
            || (type == typeof(string) && property.Name.EndsWith("AssigneeId", StringComparison.Ordinal));
    }
}
