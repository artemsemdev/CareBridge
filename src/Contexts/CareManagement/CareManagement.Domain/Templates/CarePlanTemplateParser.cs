using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Common;

namespace CareManagement.Domain.Templates;

/// <summary>
/// Parses one template file and checks it against the model's rules: the code and version of
/// <see cref="TemplateRef"/>, the code, title and kind of <see cref="MilestoneDefinition"/>, its due-date range, the
/// plan's milestone limit, and the template's own rules. Reports every problem it finds, each as
/// <c>&lt;file&gt;: &lt;property path&gt;: &lt;problem&gt;</c>.
/// </summary>
internal static partial class CarePlanTemplateParser
{
    private const string Required = "The property is required.";

    /// <summary>Parses and validates a template file.</summary>
    /// <param name="source">The file.</param>
    /// <param name="errors">Receives every problem found.</param>
    /// <returns>The template, or <see langword="null"/> when the file has at least one problem.</returns>
    public static CarePlanTemplate? Parse(CarePlanTemplateSource source, List<string> errors)
    {
        TemplateDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(source.Json, TemplateJsonContext.Default.TemplateDocument);
        }
        catch (JsonException exception)
        {
            errors.Add($"{source.Name}: {exception.Message}");
            return null;
        }

        if (document is null)
        {
            errors.Add($"{source.Name}: The file holds no template object.");
            return null;
        }

        var problems = new List<string>();
        void Fail(string path, string problem) => problems.Add($"{source.Name}: {path}: {problem}");

        var reference = ParseReference(document, Fail);
        var title = ParseTitle(document.Title, Fail);
        var prefixes = ParsePrefixes(document.DiagnosisPrefixes, Fail);
        var milestones = ParseMilestones(document.Milestones, Fail);

        if (reference is not null)
        {
            var expectedName = string.Create(CultureInfo.InvariantCulture, $"{reference.Code}.v{reference.Version}.json");
            if (!string.Equals(source.Name, expectedName, StringComparison.Ordinal))
            {
                problems.Add($"{source.Name}: The file name must be {expectedName}, from the template's code and version.");
            }
        }

        errors.AddRange(problems);
        return problems.Count == 0
            ? new CarePlanTemplate(reference!, title!, prefixes!, milestones!)
            : null;
    }

    private static TemplateRef? ParseReference(TemplateDocument document, Action<string, string> fail)
    {
        if (document.Code is null || document.Version is null)
        {
            if (document.Code is null)
            {
                fail("code", Required);
            }

            if (document.Version is null)
            {
                fail("version", Required);
            }

            return null;
        }

        var reference = TemplateRef.Create(document.Code, document.Version.Value);
        if (reference.Error is DomainError.ValidationFailed error)
        {
            fail(error.Field == "templateCode" ? "code" : "version", error.Problem);
        }

        return reference.Value as TemplateRef;
    }

    private static string? ParseTitle(string? title, Action<string, string> fail)
    {
        var trimmed = title?.Trim();
        if (title is null)
        {
            fail("title", Required);
        }
        else if (string.IsNullOrEmpty(trimmed) || trimmed.Length > CarePlanTemplate.MaxTitleLength)
        {
            fail("title", $"A template title is 1 to {CarePlanTemplate.MaxTitleLength} characters.");
        }
        else
        {
            return trimmed;
        }

        return null;
    }

    private static ReadOnlyCollection<string>? ParsePrefixes(IReadOnlyList<string?>? prefixes, Action<string, string> fail)
    {
        if (prefixes is null)
        {
            fail("diagnosisPrefixes", $"{Required} Use [] for a template that no diagnosis selects, such as the fallback.");
            return null;
        }

        var valid = new List<string>(prefixes.Count);
        var ok = true;
        for (var index = 0; index < prefixes.Count; index++)
        {
            var path = $"diagnosisPrefixes[{index}]";
            var prefix = prefixes[index];
            if (prefix is null || !DiagnosisPrefixFormat().IsMatch(prefix))
            {
                fail(path, "A diagnosis prefix is the start of an ICD-10-CM code in upper-case dotted form, such as I50 or I50.2.");
                ok = false;
            }
            else if (valid.Contains(prefix, StringComparer.Ordinal))
            {
                fail(path, $"The prefix {prefix} is listed twice.");
                ok = false;
            }
            else
            {
                valid.Add(prefix);
            }
        }

        return ok ? valid.AsReadOnly() : null;
    }

    private static ReadOnlyCollection<TemplateMilestone>? ParseMilestones(
        IReadOnlyList<TemplateMilestoneDocument?>? milestones,
        Action<string, string> fail)
    {
        if (milestones is null)
        {
            fail("milestones", Required);
            return null;
        }

        if (milestones.Count is 0 or > CarePlan.MaxMilestones)
        {
            fail("milestones", $"A template has 1 to {CarePlan.MaxMilestones} milestones.");
            return null;
        }

        var valid = new List<TemplateMilestone>(milestones.Count);
        var ok = true;
        for (var index = 0; index < milestones.Count; index++)
        {
            var path = $"milestones[{index}]";
            if (ParseMilestone(milestones[index], path, fail) is not { } milestone)
            {
                ok = false;
            }
            else if (valid.Exists(other => other.Code == milestone.Code))
            {
                fail($"{path}.code", $"The milestone code {milestone.Code} is used twice in the template.");
                ok = false;
            }
            else
            {
                valid.Add(milestone);
            }
        }

        return ok ? valid.AsReadOnly() : null;
    }

    private static TemplateMilestone? ParseMilestone(TemplateMilestoneDocument? milestone, string path, Action<string, string> fail)
    {
        if (milestone is null)
        {
            fail(path, "A milestone is an object.");
            return null;
        }

        var ok = true;
        void Require(object? value, string property)
        {
            if (value is null)
            {
                fail($"{path}.{property}", Required);
                ok = false;
            }
        }

        Require(milestone.Code, "code");
        Require(milestone.Title, "title");
        Require(milestone.Kind, "kind");
        Require(milestone.DueAfterDays, "dueAfterDays");

        MilestoneKind kind = default;
        if (milestone.Kind is not null && !TryParseKind(milestone.Kind, out kind))
        {
            fail($"{path}.kind", $"'{milestone.Kind}' is not a milestone kind; use one of {string.Join(", ", Enum.GetNames<MilestoneKind>())}.");
            ok = false;
        }

        if (milestone.DueAfterDays is < 0 or > MilestoneDefinition.MaxDaysAfterDischarge)
        {
            fail($"{path}.dueAfterDays", $"A milestone falls due 0 to {MilestoneDefinition.MaxDaysAfterDischarge} days after discharge.");
            ok = false;
        }

        if (!ok)
        {
            return null;
        }

        // The model's own rules for a milestone's code and title (the kind is checked above); the due date is computed
        // per discharge when the template is instantiated.
        var definition = MilestoneDefinition.Create(milestone.Code, milestone.Title, kind, default);
        if (definition.Value is not MilestoneDefinition valid)
        {
            var error = (DomainError.ValidationFailed)definition.Error!;
            fail($"{path}.{(error.Field == "milestoneCode" ? "code" : "title")}", error.Problem);
            return null;
        }

        return new TemplateMilestone(valid.Code, valid.Title, valid.Kind, milestone.DueAfterDays!.Value);
    }

    /// <summary>Accepts the exact name of a <see cref="MilestoneKind"/> only: no numbers, no other casing.</summary>
    private static bool TryParseKind(string name, out MilestoneKind kind)
    {
        kind = default;
        return Enum.GetNames<MilestoneKind>().Contains(name, StringComparer.Ordinal)
            && Enum.TryParse(name, ignoreCase: false, out kind);
    }

    /// <summary>A whole ICD-10-CM code or a prefix of one, in the dotted form <see cref="Cases.DiagnosisCode"/> uses.</summary>
    [GeneratedRegex(@"^[A-Z]([0-9]([0-9AB](\.[0-9A-Z]{1,4})?)?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex DiagnosisPrefixFormat();
}
