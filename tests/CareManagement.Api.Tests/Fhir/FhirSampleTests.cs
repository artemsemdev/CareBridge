using CareManagement.Api.Features.FhirIntake;
using Microsoft.AspNetCore.Http;

namespace CareManagement.Api.Tests.Fhir;

/// <summary>
/// Every Bundle of <c>samples/fhir</c> as committed, through the facade's parsing and intake rules
/// (<see cref="IngestDischargeBundleHandler.Evaluate"/>) with the clock at the samples' date, without a database: the valid
/// ones are accepted with the intake their content says, the invalid ones are refused with the status and the element
/// each is about. <see cref="FhirIntakeTests"/> sends the same files to the running API.
/// </summary>
public sealed class FhirSampleTests
{
    private static readonly DischargeDiagnosisValueSet ValueSet = DischargeDiagnosisValueSet.Load();

    /// <summary>What each valid sample carries: the patient reference, the primary diagnosis and the discharge date.</summary>
    private static readonly Dictionary<string, (string PatientRef, string Diagnosis, DateOnly Discharged)> Expected = new(StringComparer.Ordinal)
    {
        ["copd-exacerbation-discharge.json"] = ("PT-0091002", "J44.1", new DateOnly(2026, 11, 28)),
        ["heart-failure-discharge.json"] = ("PT-0091001", "I50.9", new DateOnly(2026, 11, 30)),
        ["pneumonia-discharge.json"] = ("PT-0091004", "J18.9", new DateOnly(2026, 11, 27)),
        ["post-surgical-discharge.json"] = ("PT-0091003", "Z47.1", new DateOnly(2026, 12, 1)),
    };

    /// <summary>Why each invalid sample is refused: the status and the FHIRPath of the element at fault.</summary>
    private static readonly Dictionary<string, (int Status, string Expression)> Refusals = new(StringComparer.Ordinal)
    {
        ["invalid/batch-bundle.json"] = (StatusCodes.Status422UnprocessableEntity, "Bundle.type"),
        ["invalid/diagnosis-outside-value-set.json"] = (StatusCodes.Status422UnprocessableEntity, "Bundle.entry[2].resource.code.coding[0].code"),
        ["invalid/discharge-in-the-future.json"] = (StatusCodes.Status422UnprocessableEntity, "Bundle.entry[1].resource.period.end"),
        ["invalid/encounter-without-class.json"] = (StatusCodes.Status400BadRequest, "Bundle.entry[1].resource.class"),
    };

    public static TheoryData<string> InvalidCases => [.. FhirSamples.Invalid];

    [Fact]
    public void TheSamples_AreAllDescribedHere()
    {
        FhirSamples.Valid.ShouldNotBeEmpty();
        FhirSamples.Invalid.ShouldNotBeEmpty();
        FhirSamples.Valid.ShouldBe([.. Expected.Keys.Order(StringComparer.Ordinal)], "every valid sample has a row in Expected");
        FhirSamples.Invalid.ShouldBe([.. Refusals.Keys.Order(StringComparer.Ordinal)], "every invalid sample has a row in Refusals");
    }

    [Theory]
    [MemberData(nameof(FhirSamples.ValidCases), MemberType = typeof(FhirSamples))]
    public void AValidSample_IsAccepted_WithTheIntakeItCarries(string name)
    {
        var evaluation = IngestDischargeBundleHandler.Evaluate(FhirSamples.Bytes(name), ValueSet, FhirSamples.AsOf);

        evaluation.Issues.ShouldBeEmpty();
        evaluation.Status.ShouldBe(StatusCodes.Status200OK);
        var intake = evaluation.Intake.ShouldNotBeNull();
        var (patientRef, diagnosis, discharged) = Expected[name];
        intake.PatientRef.Value.ShouldBe(patientRef);
        intake.PrimaryDiagnosis.Value.ShouldBe(diagnosis);
        intake.DischargeDate.Value.ShouldBe(discharged);
        intake.EntryRoles.Count.ShouldBe(FhirSamples.Bundle(name).Entry.Count);
        intake.EntryRoles.Count(role => role == DischargeEntryRole.PrimaryCondition).ShouldBe(1);
    }

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public void AnInvalidSample_IsRefused_WithTheElementAtFault(string name)
    {
        var evaluation = IngestDischargeBundleHandler.Evaluate(FhirSamples.Bytes(name), ValueSet, FhirSamples.AsOf);

        evaluation.Intake.ShouldBeNull();
        var (status, expression) = Refusals[name];
        evaluation.Status.ShouldBe(status);
        evaluation.Issues.ShouldContain(issue => issue.Expression.Contains(expression));
    }
}
