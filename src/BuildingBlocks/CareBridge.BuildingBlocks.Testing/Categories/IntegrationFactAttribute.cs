using System.Runtime.CompilerServices;
using Xunit.v3;

namespace CareBridge.BuildingBlocks.Testing.Categories;

/// <summary>
/// A <see cref="FactAttribute"/> for a test that needs Docker. It carries the trait
/// <c>Category=Integration</c> and is skipped when <see cref="DockerAvailability.ShouldRun"/> is false.
/// </summary>
/// <example>
/// <code>
/// [IntegrationFact]
/// public async Task Migrations_ApplyToEmptyDatabase() { ... }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class IntegrationFactAttribute : FactAttribute, ITraitAttribute
{
    /// <summary>Initializes a new instance of the <see cref="IntegrationFactAttribute"/> class.</summary>
    /// <param name="sourceFilePath">Provided by the compiler. Do not pass a value.</param>
    /// <param name="sourceLineNumber">Provided by the compiler. Do not pass a value.</param>
    public IntegrationFactAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = DockerAvailability.SkipReason;
        SkipType = typeof(DockerAvailability);
        SkipUnless = nameof(DockerAvailability.ShouldRun);
    }

    /// <inheritdoc />
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() =>
        [new(TestCategories.TraitName, TestCategories.Integration)];
}

/// <summary>
/// A <see cref="TheoryAttribute"/> for a data-driven test that needs Docker. It carries the trait
/// <c>Category=Integration</c> and is skipped when <see cref="DockerAvailability.ShouldRun"/> is false.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class IntegrationTheoryAttribute : TheoryAttribute, ITraitAttribute
{
    /// <summary>Initializes a new instance of the <see cref="IntegrationTheoryAttribute"/> class.</summary>
    /// <param name="sourceFilePath">Provided by the compiler. Do not pass a value.</param>
    /// <param name="sourceLineNumber">Provided by the compiler. Do not pass a value.</param>
    public IntegrationTheoryAttribute(
        [CallerFilePath] string? sourceFilePath = null,
        [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        Skip = DockerAvailability.SkipReason;
        SkipType = typeof(DockerAvailability);
        SkipUnless = nameof(DockerAvailability.ShouldRun);
    }

    /// <inheritdoc />
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() =>
        [new(TestCategories.TraitName, TestCategories.Integration)];
}
