using System.Reflection;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using CareBridge.BuildingBlocks.Contracts;

namespace Contracts.Tests.Phi;

/// <summary>A property of an event payload that breaks the PHI policy.</summary>
/// <param name="Path">The JSON path of the property, for example <c>$.homeAddress.street</c>.</param>
/// <param name="Reason">Why the property is rejected.</param>
internal sealed record PhiViolation(string Path, string Reason)
{
    public override string ToString() => $"{Path}: {Reason}";
}

/// <summary>
/// Inspects an event payload, as it is serialized on the wire, for properties that could carry PHI: forbidden
/// names (people's names, contact details, dates of birth, identifiers, free text), free-text strings and field kinds
/// outside the allowlist. See <see cref="PhiPolicy"/>.
/// </summary>
internal static partial class PhiGuard
{
    public static IReadOnlyList<PhiViolation> Inspect(IntegrationEventDescriptor descriptor, PhiPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(policy);

        var violations = new List<PhiViolation>();
        InspectObject(descriptor.ClrType, "$", [descriptor.ClrType], violations);

        return
        [
            .. violations.Where(violation =>
                !policy.Exceptions.ContainsKey($"{descriptor.MessageTypeName}:{violation.Path}")),
        ];
    }

    private static void InspectObject(Type type, string path, HashSet<Type> visiting, List<PhiViolation> violations)
    {
        var typeInfo = IntegrationEventJson.Options.GetTypeInfo(type);
        foreach (var property in typeInfo.Properties)
        {
            var clrName = (property.AttributeProvider as MemberInfo)?.Name ?? property.Name;
            var propertyPath = $"{path}.{property.Name}";

            var forbiddenWord = FindForbiddenWord(clrName) ?? FindForbiddenWord(property.Name);
            if (forbiddenWord is not null)
            {
                violations.Add(new(propertyPath, $"the name contains '{forbiddenWord}', which identifies a person, contact details, a date of birth or free text"));
            }

            InspectValue(property.PropertyType, clrName, propertyPath, visiting, violations);
        }
    }

    private static void InspectValue(Type type, string clrName, string path, HashSet<Type> visiting, List<PhiViolation> violations)
    {
        var valueType = Nullable.GetUnderlyingType(type) ?? type;

        if (valueType.IsEnum || PhiPolicy.AllowedScalarTypes.Contains(valueType))
        {
            return;
        }

        if (valueType == typeof(string))
        {
            var lastWord = Words(clrName).LastOrDefault();
            if (lastWord is null || !PhiPolicy.AllowedStringSuffixes.Contains(lastWord))
            {
                violations.Add(new(path, "free-text string: a string must be a code or key whose name ends in Code or Key"));
            }

            return;
        }

        if (valueType == typeof(DateTime))
        {
            violations.Add(new(path, "DateTime is not an allowed field kind; use DateTimeOffset in UTC"));
            return;
        }

        var typeInfo = IntegrationEventJson.Options.GetTypeInfo(valueType);
        switch (typeInfo.Kind)
        {
            case JsonTypeInfoKind.Enumerable when typeInfo.ElementType is not null:
                InspectValue(typeInfo.ElementType, clrName, $"{path}[]", visiting, violations);
                return;

            case JsonTypeInfoKind.Dictionary:
                violations.Add(new(path, "dictionaries are untyped key/value bags; use a record with named fields"));
                return;

            case JsonTypeInfoKind.Object when IsContractRecord(valueType):
                if (visiting.Add(valueType))
                {
                    InspectObject(valueType, path, visiting, violations);
                    visiting.Remove(valueType);
                }

                return;

            default:
                violations.Add(new(path, $"{valueType.Name} is not an allowed field kind (identifiers, codes, enums, numbers, booleans, timestamps and records of these)"));
                return;
        }
    }

    private static bool IsContractRecord(Type type) =>
        type != typeof(object)
        && type.Namespace?.StartsWith("System", StringComparison.Ordinal) is not true;

    private static string? FindForbiddenWord(string name) =>
        Words(name).FirstOrDefault(PhiPolicy.ForbiddenNameWords.Contains);

    private static IEnumerable<string> Words(string name) =>
        WordPattern().Matches(name).Select(match => match.Value);

    // PascalCase and camelCase words, acronyms (DOB, MRN) and digit runs.
    [GeneratedRegex("[A-Z]?[a-z]+|[A-Z]+(?![a-z])|[0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex WordPattern();
}
