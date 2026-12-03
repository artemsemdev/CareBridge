using System.Collections.ObjectModel;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;

namespace CareManagement.Domain.Templates;

/// <summary>
/// Every care plan template version, loaded from data and validated up front, with the rules that pick one:
/// <list type="bullet">
/// <item>A new plan uses the <b>latest version</b> of a template (<see cref="SelectFor"/>).</item>
/// <item>The template whose diagnosis prefix is the <b>longest prefix</b> of the case's diagnosis code wins, for
/// example <c>I50.2</c> before <c>I50</c> for <c>I50.22</c>; without a match it is <see cref="FallbackCode"/>.</item>
/// <item>An existing plan resolves the exact version it recorded (<see cref="Find"/>).</item>
/// </list>
/// Loading fails with a <see cref="CarePlanTemplateException"/> that lists every problem when a template file is
/// broken, two files define the same version, the fallback template is missing, or two templates claim the same
/// prefix in their latest versions. Load the catalog once at startup and share it; it is immutable.
/// </summary>
public sealed class CarePlanTemplateCatalog
{
    /// <summary>The code of the template used when no template claims the diagnosis.</summary>
    public const string FallbackCode = "general";

    /// <summary>The prefix of the embedded template resources; the rest of the name is the file name.</summary>
    public const string ResourcePrefix = "CareManagement.Domain.Templates.";

    private readonly Dictionary<TemplateRef, CarePlanTemplate> _byReference;
    private readonly (string Prefix, CarePlanTemplate Template)[] _prefixesLongestFirst;

    private CarePlanTemplateCatalog(IReadOnlyList<CarePlanTemplate> templates, IReadOnlyList<CarePlanTemplate> latest)
    {
        Templates = templates;
        LatestTemplates = latest;
        Fallback = latest.Single(template => template.Reference.Code == FallbackCode);
        _byReference = templates.ToDictionary(template => template.Reference);
        _prefixesLongestFirst =
        [
            .. latest
                .SelectMany(template => template.DiagnosisPrefixes.Select(prefix => (prefix, template)))
                .OrderByDescending(entry => entry.prefix.Length)
                .ThenBy(entry => entry.prefix, StringComparer.Ordinal),
        ];
    }

    /// <summary>Gets every template version, ordered by code, then version.</summary>
    public IReadOnlyList<CarePlanTemplate> Templates { get; }

    /// <summary>Gets the latest version of each template, ordered by code. Only these are selected for new plans.</summary>
    public IReadOnlyList<CarePlanTemplate> LatestTemplates { get; }

    /// <summary>Gets the latest version of the <see cref="FallbackCode"/> template.</summary>
    public CarePlanTemplate Fallback { get; }

    /// <summary>Loads the templates compiled into this assembly: every <c>Templates/*.json</c> file of the project.</summary>
    /// <returns>The catalog.</returns>
    /// <exception cref="CarePlanTemplateException">A template is broken or the set of templates is inconsistent.</exception>
    public static CarePlanTemplateCatalog LoadEmbedded()
    {
        var assembly = typeof(CarePlanTemplateCatalog).Assembly;
        var sources = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)
                && name.EndsWith(".json", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(name =>
            {
                using var stream = assembly.GetManifestResourceStream(name)!;
                using var reader = new StreamReader(stream);
                return new CarePlanTemplateSource(name[ResourcePrefix.Length..], reader.ReadToEnd());
            })
            .ToList();
        return Load(sources);
    }

    /// <summary>Loads templates from the given files, for example in tests or from another store.</summary>
    /// <param name="sources">The template files.</param>
    /// <returns>The catalog.</returns>
    /// <exception cref="CarePlanTemplateException">A template is broken or the set of templates is inconsistent.</exception>
    public static CarePlanTemplateCatalog Load(IEnumerable<CarePlanTemplateSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        var errors = new List<string>();
        var templates = new List<CarePlanTemplate>();
        foreach (var source in sources)
        {
            ArgumentNullException.ThrowIfNull(source, nameof(sources));
            if (CarePlanTemplateParser.Parse(source, errors) is { } template)
            {
                templates.Add(template);
            }
        }

        foreach (var duplicate in templates.GroupBy(template => template.Reference).Where(group => group.Count() > 1))
        {
            errors.Add($"Template {duplicate.Key} is defined {duplicate.Count()} times; each version is one file.");
        }

        var latest = templates
            .GroupBy(template => template.Reference.Code, StringComparer.Ordinal)
            .Select(group => group.MaxBy(template => template.Reference.Version)!)
            .OrderBy(template => template.Reference.Code, StringComparer.Ordinal)
            .ToList();

        if (!latest.Exists(template => template.Reference.Code == FallbackCode))
        {
            errors.Add($"The fallback template '{FallbackCode}' is missing; a diagnosis no template claims needs it.");
        }

        var claims = latest.SelectMany(template => template.DiagnosisPrefixes.Select(prefix => (prefix, template)));
        foreach (var claim in claims.GroupBy(entry => entry.prefix, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            errors.Add(
                $"The diagnosis prefix {claim.Key} is claimed by more than one template: "
                + $"{string.Join(", ", claim.Select(entry => entry.template.Reference))}. Each prefix selects one template.");
        }

        if (errors.Count > 0)
        {
            throw new CarePlanTemplateException(errors.AsReadOnly());
        }

        var ordered = templates
            .OrderBy(template => template.Reference.Code, StringComparer.Ordinal)
            .ThenBy(template => template.Reference.Version)
            .ToList();
        return new CarePlanTemplateCatalog(new ReadOnlyCollection<CarePlanTemplate>(ordered), latest.AsReadOnly());
    }

    /// <summary>
    /// Selects the template for a new plan: the latest version of the template with the longest diagnosis prefix
    /// that the code starts with, or <see cref="Fallback"/> when none does.
    /// </summary>
    /// <param name="diagnosis">The case's primary diagnosis.</param>
    /// <returns>The template.</returns>
    public CarePlanTemplate SelectFor(DiagnosisCode diagnosis)
    {
        ArgumentNullException.ThrowIfNull(diagnosis);

        foreach (var (prefix, template) in _prefixesLongestFirst)
        {
            if (diagnosis.Value.StartsWith(prefix, StringComparison.Ordinal))
            {
                return template;
            }
        }

        return Fallback;
    }

    /// <summary>Finds a template version, for example the one an existing plan recorded.</summary>
    /// <param name="reference">The template's code and version.</param>
    /// <returns>The template, or <see cref="DomainError.ValidationFailed"/> when the catalog has no such version.</returns>
    public Result<CarePlanTemplate> Find(TemplateRef reference)
    {
        ArgumentNullException.ThrowIfNull(reference);

        return _byReference.TryGetValue(reference, out var template)
            ? template
            : new DomainError.ValidationFailed("template", "No care plan template has this code and version.");
    }
}
