using System.ComponentModel.DataAnnotations;

namespace CareBridge.BuildingBlocks.Api.Validation;

/// <summary>
/// Rejects <see cref="Guid.Empty"/>, which every CareBridge identifier treats as "no id". Apply it to a route or query
/// parameter or to a request property; the built-in Minimal API validation reports it as a <c>400</c> validation
/// problem. <see langword="null"/> is valid (combine with <see cref="RequiredAttribute"/> on a <c>Guid?</c> if needed).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class NotEmptyGuidAttribute : ValidationAttribute
{
    /// <summary>Initializes a new instance of the <see cref="NotEmptyGuidAttribute"/> class.</summary>
    public NotEmptyGuidAttribute()
        : base("The {0} must not be empty.")
    {
    }

    /// <inheritdoc />
    public override bool IsValid(object? value) => value is not Guid guid || guid != Guid.Empty;
}
