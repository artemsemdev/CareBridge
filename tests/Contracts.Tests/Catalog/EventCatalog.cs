using System.Reflection;
using CareBridge.BuildingBlocks.Contracts;

namespace Contracts.Tests.Catalog;

/// <summary>
/// The integration events found in a set of assemblies, with their contract identities and every problem that
/// prevents an event from being a valid contract. <see cref="Repository"/> is built from the real
/// <c>*.Contracts</c> projects; the self-tests build their own catalog from the fixture assemblies.
/// </summary>
internal sealed class EventCatalog
{
    private static readonly Lazy<EventCatalog> LazyRepository = new(BuildFromRepository);

    public EventCatalog(IEnumerable<Assembly> assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);

        Assemblies = [.. assemblies.OrderBy(assembly => assembly.GetName().Name, StringComparer.Ordinal)];

        var problems = new List<string>();
        var events = new Dictionary<string, IntegrationEventDescriptor>(StringComparer.Ordinal);

        foreach (var type in Assemblies.SelectMany(EventTypesIn).OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            if (!type.IsPublic && !type.IsNestedPublic)
            {
                problems.Add($"{type.FullName} is an integration event but is not public.");
                continue;
            }

            if (!IntegrationEventDescriptor.TryCreate(type, out var descriptor, out var error))
            {
                problems.Add(error);
                continue;
            }

            if (events.TryGetValue(descriptor.MessageTypeName, out var existing))
            {
                problems.Add(
                    $"{type.FullName} and {existing.ClrType.FullName} both declare {descriptor.MessageTypeName}. "
                    + "A type name and version identify exactly one event.");
                continue;
            }

            events.Add(descriptor.MessageTypeName, descriptor);
        }

        Events = [.. events.Values.OrderBy(descriptor => descriptor.MessageTypeName, StringComparer.Ordinal)];
        Problems = problems;
    }

    /// <summary>Gets the catalog of the real integration events in this repository.</summary>
    public static EventCatalog Repository => LazyRepository.Value;

    public IReadOnlyList<Assembly> Assemblies { get; }

    /// <summary>Gets the valid integration events, ordered by message type name.</summary>
    public IReadOnlyList<IntegrationEventDescriptor> Events { get; }

    /// <summary>Gets why some types are not valid integration events. Empty when every event is valid.</summary>
    public IReadOnlyList<string> Problems { get; }

    public IntegrationEventDescriptor Find(string messageTypeName) =>
        Events.SingleOrDefault(descriptor => descriptor.MessageTypeName == messageTypeName)
        ?? throw new ArgumentException($"{messageTypeName} is not part of the catalog.", nameof(messageTypeName));

    private static IEnumerable<Type> EventTypesIn(Assembly assembly) =>
        assembly.GetTypes().Where(type =>
            typeof(IIntegrationEvent).IsAssignableFrom(type)
            && type is { IsInterface: false, IsAbstract: false });

    private static EventCatalog BuildFromRepository() =>
        new(ContractsLayout.ContractsProjectNames().Select(Load));

    private static Assembly Load(string projectName)
    {
        try
        {
            return Assembly.Load(new AssemblyName(projectName));
        }
        catch (FileNotFoundException exception)
        {
            throw new InvalidOperationException(
                $"{projectName} was not built next to the contract tests. Check that tests/Contracts.Tests still "
                + "references it through its wildcard and that the project does not override AssemblyName.",
                exception);
        }
    }
}
