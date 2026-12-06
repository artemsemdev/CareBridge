using System.Globalization;
using CareManagement.Api.Features.Fhir;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;
using Hl7.Fhir.Model;
using IssueType = Hl7.Fhir.Model.OperationOutcome.IssueType;

namespace CareManagement.Api.Features.FhirIntake;

/// <summary>
/// The intake rules for a discharge Bundle that is already valid R4 (ADR-022), without I/O: it maps the Bundle onto the
/// three inputs of case intake (<see cref="OpenCase.CaseIntake"/>) or explains, as <c>OperationOutcome</c> issues with the
/// FHIRPath of each element at fault, why it cannot. The rules:
/// <list type="bullet">
/// <item><description>A <c>transaction</c> Bundle of 1 to <see cref="MaxEntries"/> entries; each entry has a <c>fullUrl</c>,
/// a resource of type Patient, Encounter or Condition and a request <c>POST</c> to that type.</description></item>
/// <item><description>Exactly one Patient, with one identifier of <see cref="FhirConventions.PatientRefSystem"/>: the
/// synthetic patient reference. Nothing else of the Patient is read.</description></item>
/// <item><description>Exactly one Encounter: <c>finished</c>, its subject the Patient, and <c>period.end</c> a full date
/// that is a valid discharge date (today or up to 365 days ago, the domain's rule).</description></item>
/// <item><description>One or more Conditions: each about the Patient (and the Encounter, if it names one), not refuted
/// or entered in error, with an ICD-10-CM coding in the <see cref="DischargeDiagnosisValueSet"/>. The primary diagnosis
/// is the Condition that <c>Encounter.diagnosis</c> ranks 1, or the only Condition.</description></item>
/// </list>
/// References between entries are by <c>fullUrl</c> (for example <c>urn:uuid:...</c>), as in any transaction.
/// </summary>
internal static class DischargeBundleReader
{
    /// <summary>The most entries a discharge Bundle may have.</summary>
    public const int MaxEntries = 50;

    private const string VerificationStatusSystem = "http://terminology.hl7.org/CodeSystem/condition-ver-status";

    private static readonly string[] AcceptedTypes = ["Patient", "Encounter", "Condition"];

    private static readonly string[] RejectedVerificationStatuses = ["refuted", "entered-in-error"];

    /// <summary>Reads a Bundle.</summary>
    /// <param name="bundle">The Bundle, valid R4.</param>
    /// <param name="valueSet">The diagnoses intake accepts.</param>
    /// <param name="now">The current time, for the discharge date's range.</param>
    /// <returns>The intake, or the issues that refuse the Bundle.</returns>
    public static DischargeBundleReading Read(Bundle bundle, DischargeDiagnosisValueSet valueSet, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(valueSet);

        if (bundle.Type != Bundle.BundleType.Transaction)
        {
            return Refused(Issue(IssueType.BusinessRule, "Intake accepts a transaction Bundle: Bundle.type must be transaction.", "Bundle.type"));
        }

        if (bundle.Entry.Count == 0)
        {
            return Refused(Issue(IssueType.Required, "The Bundle has no entries: send one Patient, one Encounter and its Conditions.", "Bundle.entry"));
        }

        if (bundle.Entry.Count > MaxEntries)
        {
            return Refused(Issue(IssueType.TooCostly, $"A discharge Bundle has at most {MaxEntries} entries.", "Bundle.entry"));
        }

        var issues = new List<OperationOutcome.IssueComponent>();
        CheckEntries(bundle, issues);
        if (issues.Count > 0)
        {
            return Refused(issues);
        }

        var patients = IndexesOf(bundle, "Patient");
        var encounters = IndexesOf(bundle, "Encounter");
        var conditions = IndexesOf(bundle, "Condition");
        if (patients.Count != 1)
        {
            issues.Add(Issue(IssueType.BusinessRule, "A discharge Bundle has exactly one Patient entry.", "Bundle.entry"));
        }

        if (encounters.Count != 1)
        {
            issues.Add(Issue(IssueType.BusinessRule, "A discharge Bundle has exactly one Encounter entry: the hospital stay.", "Bundle.entry"));
        }

        if (conditions.Count == 0)
        {
            issues.Add(Issue(IssueType.Required, "A discharge Bundle has at least one Condition entry: the diagnoses.", "Bundle.entry"));
        }

        if (issues.Count > 0)
        {
            return Refused(issues);
        }

        var patientIndex = patients[0];
        var encounterIndex = encounters[0];
        // CheckEntries made sure that every entry has a resource and a fullUrl.
        var patientUrl = bundle.Entry[patientIndex].FullUrl!;
        var encounterUrl = bundle.Entry[encounterIndex].FullUrl!;

        var patientRef = ReadPatient((Patient)bundle.Entry[patientIndex].Resource!, patientIndex, issues);
        var dischargeDate = ReadEncounter((Encounter)bundle.Entry[encounterIndex].Resource!, encounterIndex, patientUrl, now, issues);
        var diagnoses = conditions.ToDictionary(
            index => index,
            index => ReadCondition((Condition)bundle.Entry[index].Resource!, index, patientUrl, encounterUrl, valueSet, issues));
        var primary = SelectPrimary(bundle, encounterIndex, conditions, issues);

        if (issues.Count > 0 || patientRef is null || dischargeDate is null || primary is not { } primaryIndex
            || diagnoses[primaryIndex] is not { } primaryDiagnosis)
        {
            return Refused(issues);
        }

        var roles = bundle.Entry.Select((entry, index) => index switch
        {
            _ when index == patientIndex => DischargeEntryRole.Patient,
            _ when index == encounterIndex => DischargeEntryRole.Encounter,
            _ when index == primaryIndex => DischargeEntryRole.PrimaryCondition,
            _ => DischargeEntryRole.SecondaryCondition,
        }).ToList();

        return new DischargeBundleReading(
            new DischargeIntake(
                patientRef.Value.PatientRef,
                primaryDiagnosis.Code,
                dischargeDate.Value.Date,
                roles,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["patientRef"] = patientRef.Value.Expression,
                    ["diagnosisCode"] = primaryDiagnosis.Expression,
                    ["dischargeDate"] = dischargeDate.Value.Expression,
                }),
            []);
    }

    private static void CheckEntries(Bundle bundle, List<OperationOutcome.IssueComponent> issues)
    {
        var fullUrls = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < bundle.Entry.Count; index++)
        {
            var entry = bundle.Entry[index];
            var at = Entry(index);
            if (entry.Resource is not { } resource)
            {
                issues.Add(Issue(IssueType.Required, "Every entry needs a resource.", $"{at}.resource"));
                continue;
            }

            var type = resource.TypeName;
            if (!AcceptedTypes.Contains(type, StringComparer.Ordinal))
            {
                issues.Add(Issue(IssueType.NotSupported, "Intake accepts Patient, Encounter and Condition entries only.", $"{at}.resource"));
                continue;
            }

            if (entry.Request is not { } request)
            {
                issues.Add(Issue(IssueType.Required, $"Every entry of a transaction needs a request: POST to {type}.", $"{at}.request"));
            }
            else
            {
                if (request.Method != Bundle.HTTPVerb.POST)
                {
                    issues.Add(Issue(IssueType.NotSupported, "Intake creates: every entry's request.method must be POST.", $"{at}.request.method"));
                }

                if (!string.Equals(request.Url, type, StringComparison.Ordinal))
                {
                    issues.Add(Issue(IssueType.Invalid, $"A {type} entry's request.url must be {type}.", $"{at}.request.url"));
                }
            }

            if (string.IsNullOrEmpty(entry.FullUrl))
            {
                issues.Add(Issue(IssueType.Required, "Every entry needs a fullUrl, such as urn:uuid:..., for the references between entries.", $"{at}.fullUrl"));
            }
            else if (!fullUrls.Add(entry.FullUrl))
            {
                issues.Add(Issue(IssueType.Invalid, "Two entries have the same fullUrl.", $"{at}.fullUrl"));
            }
        }
    }

    private static (PatientRef PatientRef, string Expression)? ReadPatient(Patient patient, int index, List<OperationOutcome.IssueComponent> issues)
    {
        var at = $"{Entry(index)}.resource";
        var identifiers = patient.Identifier
            .Select((identifier, position) => (identifier, position))
            .Where(candidate => candidate.identifier.System == FhirConventions.PatientRefSystem)
            .ToList();
        if (identifiers.Count != 1)
        {
            issues.Add(Issue(
                IssueType.Required,
                $"The Patient needs exactly one identifier of the system {FhirConventions.PatientRefSystem}: the synthetic patient reference, PT- and 6 to 10 digits.",
                $"{at}.identifier"));
            return null;
        }

        var (found, position) = identifiers[0];
        var expression = $"{at}.identifier[{position}].value";
        var created = PatientRef.Create(found.Value);
        if (created.Value is PatientRef patientRef)
        {
            return (patientRef, expression);
        }

        issues.Add(Issue(IssueType.Value, (created.Error as DomainError.ValidationFailed)?.Problem ?? "The patient reference is not valid.", expression));
        return null;
    }

    private static (DischargeDate Date, string Expression)? ReadEncounter(
        Encounter encounter,
        int index,
        string patientUrl,
        DateTimeOffset now,
        List<OperationOutcome.IssueComponent> issues)
    {
        var at = $"{Entry(index)}.resource";
        if (encounter.Status != Encounter.EncounterStatus.Finished)
        {
            issues.Add(Issue(IssueType.BusinessRule, "Intake follows a discharge: the Encounter's status must be finished.", $"{at}.status"));
        }

        CheckReference(encounter.Subject, patientUrl, "The Encounter's subject must reference the Patient entry by its fullUrl.", $"{at}.subject", issues);

        var expression = $"{at}.period.end";
        var end = encounter.Period?.End;
        if (string.IsNullOrEmpty(end))
        {
            issues.Add(Issue(IssueType.Required, "The Encounter needs period.end: the discharge date.", expression));
            return null;
        }

        // The calendar date as the hospital recorded it, before any time and offset: 2026-11-28T23:30:00-05:00 is the 28th.
        if (end.Length < 10 || !DateOnly.TryParseExact(end[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            issues.Add(Issue(IssueType.Value, "The Encounter's period.end must be at least a full date (YYYY-MM-DD): the discharge date.", expression));
            return null;
        }

        var discharge = DischargeDate.Create(date, now);
        if (discharge.Value is DischargeDate dischargeDate)
        {
            return (dischargeDate, expression);
        }

        issues.Add(Issue(IssueType.BusinessRule, (discharge.Error as DomainError.ValidationFailed)?.Problem ?? "The discharge date is not valid.", expression));
        return null;
    }

    private static (DiagnosisCode Code, string Expression)? ReadCondition(
        Condition condition,
        int index,
        string patientUrl,
        string encounterUrl,
        DischargeDiagnosisValueSet valueSet,
        List<OperationOutcome.IssueComponent> issues)
    {
        var at = $"{Entry(index)}.resource";
        CheckReference(condition.Subject, patientUrl, "A Condition's subject must reference the Patient entry by its fullUrl.", $"{at}.subject", issues);
        if (condition.Encounter is not null)
        {
            CheckReference(condition.Encounter, encounterUrl, "A Condition's encounter must reference the Encounter entry by its fullUrl.", $"{at}.encounter", issues);
        }

        if (condition.VerificationStatus?.Coding.Any(coding =>
                coding.System == VerificationStatusSystem && RejectedVerificationStatuses.Contains(coding.Code, StringComparer.Ordinal)) == true)
        {
            issues.Add(Issue(IssueType.BusinessRule, "A refuted Condition, or one entered in error, is not a diagnosis.", $"{at}.verificationStatus"));
        }

        var codings = condition.Code?.Coding ?? [];
        var position = codings.FindIndex(coding => coding.System == FhirConventions.Icd10CmSystem);
        if (position < 0)
        {
            issues.Add(Issue(
                IssueType.CodeInvalid,
                $"A Condition's code needs an ICD-10-CM coding (system {FhirConventions.Icd10CmSystem}).",
                $"{at}.code"));
            return null;
        }

        var expression = $"{at}.code.coding[{position}].code";
        var coding = codings[position];
        if (!valueSet.Contains(coding.System, coding.Code))
        {
            issues.Add(Issue(
                IssueType.CodeInvalid,
                $"The ICD-10-CM code is not in the value set {valueSet.Url}|{valueSet.Version}, the diagnoses intake accepts.",
                expression));
            return null;
        }

        var code = DiagnosisCode.Create(coding.Code);
        if (code.Value is DiagnosisCode diagnosisCode)
        {
            return (diagnosisCode, expression);
        }

        issues.Add(Issue(IssueType.CodeInvalid, (code.Error as DomainError.ValidationFailed)?.Problem ?? "The diagnosis code is not valid.", expression));
        return null;
    }

    private static int? SelectPrimary(Bundle bundle, int encounterIndex, List<int> conditions, List<OperationOutcome.IssueComponent> issues)
    {
        var encounter = (Encounter)bundle.Entry[encounterIndex].Resource!;
        var at = $"{Entry(encounterIndex)}.resource";
        int? primary = null;
        var ranked = 0;
        for (var position = 0; position < encounter.Diagnosis.Count; position++)
        {
            var diagnosis = encounter.Diagnosis[position];
            var target = conditions.FirstOrDefault(
                index => string.Equals(bundle.Entry[index].FullUrl, diagnosis.Condition?.Reference, StringComparison.Ordinal),
                -1);
            if (target < 0)
            {
                issues.Add(Issue(
                    IssueType.Invalid,
                    "Encounter.diagnosis must reference a Condition entry of the Bundle by its fullUrl.",
                    $"{at}.diagnosis[{position}].condition"));
                continue;
            }

            if (diagnosis.Rank == 1)
            {
                ranked++;
                primary = target;
            }
        }

        if (ranked > 1)
        {
            issues.Add(Issue(IssueType.BusinessRule, "Only one Encounter.diagnosis may have rank 1: the primary diagnosis.", $"{at}.diagnosis"));
            return null;
        }

        if (primary is null && conditions.Count == 1)
        {
            primary = conditions[0];
        }

        if (primary is null)
        {
            issues.Add(Issue(
                IssueType.BusinessRule,
                "With more than one Condition, Encounter.diagnosis must rank the primary diagnosis 1.",
                $"{at}.diagnosis"));
        }

        return primary;
    }

    private static void CheckReference(ResourceReference? reference, string target, string problem, string expression, List<OperationOutcome.IssueComponent> issues)
    {
        if (!string.Equals(reference?.Reference, target, StringComparison.Ordinal))
        {
            issues.Add(Issue(IssueType.Invalid, problem, expression));
        }
    }

    private static List<int> IndexesOf(Bundle bundle, string type) =>
        [.. bundle.Entry.Select((entry, index) => (entry, index)).Where(item => item.entry.Resource?.TypeName == type).Select(item => item.index)];

    private static string Entry(int index) => $"Bundle.entry[{index.ToString(CultureInfo.InvariantCulture)}]";

    private static OperationOutcome.IssueComponent Issue(IssueType type, string diagnostics, string expression) =>
        OperationOutcomes.Error(type, diagnostics, expression);

    private static DischargeBundleReading Refused(params IReadOnlyList<OperationOutcome.IssueComponent> issues) => new(null, issues);
}

/// <summary>What <see cref="DischargeBundleReader"/> made of a Bundle: the intake, or the issues that refuse it.</summary>
/// <param name="Intake">The intake, when the Bundle follows the rules.</param>
/// <param name="Issues">Why the Bundle is refused; empty when it is not.</param>
internal sealed record DischargeBundleReading(DischargeIntake? Intake, IReadOnlyList<OperationOutcome.IssueComponent> Issues);

/// <summary>The inputs of case intake that a discharge Bundle carries.</summary>
/// <param name="PatientRef">The synthetic patient reference, from the Patient's identifier.</param>
/// <param name="PrimaryDiagnosis">The primary diagnosis, from the primary Condition's ICD-10-CM coding.</param>
/// <param name="DischargeDate">The discharge date, from the Encounter's <c>period.end</c>.</param>
/// <param name="EntryRoles">What each entry of the Bundle is, in entry order.</param>
/// <param name="Expressions">The FHIRPath each intake field came from, by the domain's field name (<c>patientRef</c>, <c>diagnosisCode</c>, <c>dischargeDate</c>).</param>
internal sealed record DischargeIntake(
    PatientRef PatientRef,
    DiagnosisCode PrimaryDiagnosis,
    DischargeDate DischargeDate,
    IReadOnlyList<DischargeEntryRole> EntryRoles,
    IReadOnlyDictionary<string, string> Expressions);

/// <summary>What an entry of a discharge Bundle is to intake.</summary>
internal enum DischargeEntryRole
{
    /// <summary>The Patient: its identifier is the case's patient reference.</summary>
    Patient,

    /// <summary>The Encounter: it opens the case, and its end is the discharge date.</summary>
    Encounter,

    /// <summary>The Condition of the primary diagnosis.</summary>
    PrimaryCondition,

    /// <summary>Another Condition: validated, not kept (a case has one diagnosis).</summary>
    SecondaryCondition,
}
