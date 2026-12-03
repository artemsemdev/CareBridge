using CareManagement.Domain.Common;

namespace CareManagement.Domain.CarePlans;

/// <summary>
/// The care plan template a plan was created from: its code, for example <c>heart-failure</c>, and its version.
/// <see cref="Templates.CarePlanTemplateCatalog"/> holds the templates; a plan records the version it was created from.
/// </summary>
public sealed record TemplateRef
{
    private TemplateRef(string code, int version)
    {
        Code = code;
        Version = version;
    }

    /// <summary>Gets the template code (lower-case kebab-case).</summary>
    public string Code { get; }

    /// <summary>Gets the template version, 1 or higher.</summary>
    public int Version { get; }

    /// <summary>Creates a template reference.</summary>
    /// <param name="code">The template code, for example <c>heart-failure</c>.</param>
    /// <param name="version">The template version, 1 or higher.</param>
    /// <returns>The reference, or <see cref="DomainError.ValidationFailed"/>.</returns>
    public static Result<TemplateRef> Create(string? code, int version)
    {
        var trimmed = code?.Trim() ?? string.Empty;
        if (!CodeFormat.IsValid(trimmed))
        {
            return new DomainError.ValidationFailed(
                "templateCode",
                $"A template code is lower-case kebab-case of at most {CodeFormat.MaxLength} characters.");
        }

        if (version < 1)
        {
            return new DomainError.ValidationFailed("templateVersion", "A template version is 1 or higher.");
        }

        return new TemplateRef(trimmed, version);
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Code}@{Version}";
}
