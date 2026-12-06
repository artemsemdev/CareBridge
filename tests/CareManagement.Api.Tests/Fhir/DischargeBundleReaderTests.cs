using CareManagement.Api.Features.Fhir;
using CareManagement.Api.Features.FhirIntake;
using Hl7.Fhir.Model;
using IssueType = Hl7.Fhir.Model.OperationOutcome.IssueType;

namespace CareManagement.Api.Tests.Fhir;

/// <summary>
/// The intake rules of <see cref="DischargeBundleReader"/>, one at a time: each test breaks one rule of a valid sample and
/// expects one issue with the rule's type and the FHIRPath of the element at fault.
/// </summary>
public sealed class DischargeBundleReaderTests
{
    private const string OneCondition = "heart-failure-discharge.json";
    private const string TwoConditions = "copd-exacerbation-discharge.json";

    private static readonly DischargeDiagnosisValueSet ValueSet = DischargeDiagnosisValueSet.Load();

    [Fact]
    public void TheOnlyCondition_IsThePrimaryDiagnosis_AndTheRolesFollowTheEntries()
    {
        var intake = Accepted(FhirSamples.Bundle(OneCondition));

        intake.PrimaryDiagnosis.Value.ShouldBe("I50.9");
        intake.EntryRoles.ShouldBe([DischargeEntryRole.Patient, DischargeEntryRole.Encounter, DischargeEntryRole.PrimaryCondition]);
        intake.Expressions["patientRef"].ShouldBe("Bundle.entry[0].resource.identifier[0].value");
        intake.Expressions["dischargeDate"].ShouldBe("Bundle.entry[1].resource.period.end");
        intake.Expressions["diagnosisCode"].ShouldBe("Bundle.entry[2].resource.code.coding[0].code");
    }

    [Fact]
    public void TheConditionRanked1_IsThePrimaryDiagnosis_WhateverItsPlace()
    {
        var bundle = FhirSamples.Bundle(TwoConditions);
        var encounter = Resource<Encounter>(bundle);
        (encounter.Diagnosis[0].Rank, encounter.Diagnosis[1].Rank) = (2, 1);

        var intake = Accepted(bundle);

        intake.PrimaryDiagnosis.Value.ShouldBe("E11.9");
        intake.EntryRoles.ShouldBe(
            [DischargeEntryRole.Patient, DischargeEntryRole.Encounter, DischargeEntryRole.SecondaryCondition, DischargeEntryRole.PrimaryCondition]);
    }

    [Fact]
    public void TheDischargeDate_IsTheDateAsRecorded_BeforeItsTimeAndOffset()
    {
        // 2026-11-28T23:30:00-05:00 is already the 29th in UTC; the hospital discharged the patient on the 28th.
        Accepted(FhirSamples.Bundle(TwoConditions)).DischargeDate.Value.ShouldBe(new DateOnly(2026, 11, 28));
    }

    [Fact]
    public void ABatch_IsRefused() =>
        Refused(Change(OneCondition, bundle => bundle.Type = Bundle.BundleType.Batch), IssueType.BusinessRule, "Bundle.type");

    [Fact]
    public void AnEmptyBundle_IsRefused() =>
        Refused(Change(OneCondition, bundle => bundle.Entry.Clear()), IssueType.Required, "Bundle.entry");

    [Fact]
    public void ABundleOfTooManyEntries_IsRefused() =>
        Refused(
            Change(OneCondition, bundle =>
            {
                var condition = bundle.Entry[2];
                for (var copy = 0; copy < DischargeBundleReader.MaxEntries; copy++)
                {
                    var added = (Bundle.EntryComponent)condition.DeepCopy();
                    added.FullUrl = $"urn:uuid:{Guid.NewGuid()}";
                    bundle.Entry.Add(added);
                }
            }),
            IssueType.TooCostly,
            "Bundle.entry");

    [Fact]
    public void AnotherResourceType_IsNotSupported() =>
        Refused(
            Change(OneCondition, bundle => bundle.Entry.Add(new Bundle.EntryComponent
            {
                FullUrl = $"urn:uuid:{Guid.NewGuid()}",
                Resource = new Observation { Status = ObservationStatus.Final, Code = new CodeableConcept("http://loinc.org", "29463-7") },
                Request = new Bundle.RequestComponent { Method = Bundle.HTTPVerb.POST, Url = "Observation" },
            })),
            IssueType.NotSupported,
            "Bundle.entry[3].resource");

    [Fact]
    public void AnEntryThatIsNotACreate_IsNotSupported() =>
        Refused(
            Change(OneCondition, bundle => bundle.Entry[0].Request!.Method = Bundle.HTTPVerb.PUT),
            IssueType.NotSupported,
            "Bundle.entry[0].request.method");

    [Fact]
    public void ARequestUrlOfAnotherType_IsRefused() =>
        Refused(Change(OneCondition, bundle => bundle.Entry[1].Request!.Url = "Patient"), IssueType.Invalid, "Bundle.entry[1].request.url");

    [Fact]
    public void AnEntryWithoutAFullUrl_IsRefused() =>
        Refused(Change(OneCondition, bundle => bundle.Entry[2].FullUrl = null), IssueType.Required, "Bundle.entry[2].fullUrl");

    [Fact]
    public void TwoEntriesWithTheSameFullUrl_AreRefused() =>
        Refused(
            Change(OneCondition, bundle => bundle.Entry[2].FullUrl = bundle.Entry[1].FullUrl),
            IssueType.Invalid,
            "Bundle.entry[2].fullUrl");

    [Fact]
    public void TwoPatients_AreRefused() =>
        Refused(
            Change(OneCondition, bundle =>
            {
                var second = (Bundle.EntryComponent)bundle.Entry[0].DeepCopy();
                second.FullUrl = $"urn:uuid:{Guid.NewGuid()}";
                bundle.Entry.Add(second);
            }),
            IssueType.BusinessRule,
            "Bundle.entry");

    [Fact]
    public void NoCondition_IsRefused() =>
        Refused(Change(OneCondition, bundle => bundle.Entry.RemoveAt(2)), IssueType.Required, "Bundle.entry");

    [Fact]
    public void APatientWithoutTheReferenceIdentifier_IsRefused() =>
        Refused(
            Change(OneCondition, bundle => Resource<Patient>(bundle).Identifier[0].System = "urn:oid:2.16.840.1.113883.4.1"),
            IssueType.Required,
            "Bundle.entry[0].resource.identifier");

    [Theory]
    [InlineData("123456")]
    [InlineData("PT-12")]
    [InlineData("Jane Doe")]
    public void APatientReferenceOfAnotherFormat_IsRefused_WithoutEchoingIt(string value)
    {
        var issue = Refused(
            Change(OneCondition, bundle => Resource<Patient>(bundle).Identifier[0].Value = value),
            IssueType.Value,
            "Bundle.entry[0].resource.identifier[0].value");

        issue.Diagnostics.ShouldNotBeNull().ShouldNotContain(value);
    }

    [Fact]
    public void AnEncounterThatIsNotFinished_IsRefused() =>
        Refused(
            Change(OneCondition, bundle => Resource<Encounter>(bundle).Status = Encounter.EncounterStatus.InProgress),
            IssueType.BusinessRule,
            "Bundle.entry[1].resource.status");

    [Fact]
    public void AnEncounterAboutAnotherSubject_IsRefused() =>
        Refused(
            Change(OneCondition, bundle => Resource<Encounter>(bundle).Subject = new ResourceReference("Patient/somebody-else")),
            IssueType.Invalid,
            "Bundle.entry[1].resource.subject");

    [Fact]
    public void AnEncounterWithoutAnEnd_IsRefused() =>
        Refused(
            Change(OneCondition, bundle => Resource<Encounter>(bundle).Period!.End = null),
            IssueType.Required,
            "Bundle.entry[1].resource.period.end");

    [Fact]
    public void AnEndThatIsNotAFullDate_IsRefused() =>
        Refused(
            Change(OneCondition, bundle => Resource<Encounter>(bundle).Period!.End = "2026-11"),
            IssueType.Value,
            "Bundle.entry[1].resource.period.end");

    [Fact]
    public void ADischargeMoreThanAYearAgo_IsRefused_ByTheDomainRule()
    {
        var issue = Refused(
            Change(OneCondition, bundle => Resource<Encounter>(bundle).Period = new Period { Start = "2025-11-01", End = "2025-11-30" }),
            IssueType.BusinessRule,
            "Bundle.entry[1].resource.period.end");

        issue.Diagnostics.ShouldBe("The discharge date cannot be more than 365 days ago.");
    }

    [Fact]
    public void AConditionAboutAnotherSubject_IsRefused() =>
        Refused(
            Change(OneCondition, bundle => Resource<Condition>(bundle).Subject = new ResourceReference("Patient/somebody-else")),
            IssueType.Invalid,
            "Bundle.entry[2].resource.subject");

    [Fact]
    public void AConditionOfAnotherEncounter_IsRefused() =>
        Refused(
            Change(OneCondition, bundle => Resource<Condition>(bundle).Encounter = new ResourceReference("Encounter/another-stay")),
            IssueType.Invalid,
            "Bundle.entry[2].resource.encounter");

    [Theory]
    [InlineData("refuted")]
    [InlineData("entered-in-error")]
    public void ARefutedCondition_IsNotADiagnosis(string status) =>
        Refused(
            Change(OneCondition, bundle => Resource<Condition>(bundle).VerificationStatus =
                new CodeableConcept("http://terminology.hl7.org/CodeSystem/condition-ver-status", status)),
            IssueType.BusinessRule,
            "Bundle.entry[2].resource.verificationStatus");

    [Fact]
    public void AConditionWithoutAnIcd10CmCoding_IsRefused() =>
        Refused(
            Change(OneCondition, bundle => Resource<Condition>(bundle).Code = new CodeableConcept("http://snomed.info/sct", "84114007")),
            IssueType.CodeInvalid,
            "Bundle.entry[2].resource.code");

    [Theory]
    [InlineData("R69")]
    [InlineData("i50.9")]
    [InlineData("I509")]
    public void ACodeOutsideTheValueSet_IsRefused_WithoutEchoingIt(string code)
    {
        var issue = Refused(
            Change(OneCondition, bundle => Resource<Condition>(bundle).Code!.Coding[0].Code = code),
            IssueType.CodeInvalid,
            "Bundle.entry[2].resource.code.coding[0].code");

        issue.Diagnostics.ShouldNotBeNull().ShouldContain(ValueSet.Url);
        issue.Diagnostics.ShouldNotContain(code);
    }

    [Fact]
    public void ASecondaryDiagnosisOutsideTheValueSet_IsRefusedToo() =>
        Refused(
            Change(TwoConditions, bundle => ((Condition)bundle.Entry[3].Resource!).Code!.Coding[0].Code = "R69"),
            IssueType.CodeInvalid,
            "Bundle.entry[3].resource.code.coding[0].code");

    [Fact]
    public void TwoConditionsWithoutARank_AreRefused() =>
        Refused(
            Change(TwoConditions, bundle => Resource<Encounter>(bundle).Diagnosis.Clear()),
            IssueType.BusinessRule,
            "Bundle.entry[1].resource.diagnosis");

    [Fact]
    public void TwoConditionsRanked1_AreRefused() =>
        Refused(
            Change(TwoConditions, bundle => Resource<Encounter>(bundle).Diagnosis[1].Rank = 1),
            IssueType.BusinessRule,
            "Bundle.entry[1].resource.diagnosis");

    [Fact]
    public void ADiagnosisThatIsNotAConditionOfTheBundle_IsRefused() =>
        Refused(
            Change(TwoConditions, bundle => Resource<Encounter>(bundle).Diagnosis[1].Condition = new ResourceReference("Condition/elsewhere")),
            IssueType.Invalid,
            "Bundle.entry[1].resource.diagnosis[1].condition");

    private static Bundle Change(string sample, Action<Bundle> change)
    {
        var bundle = FhirSamples.Bundle(sample);
        change(bundle);
        return bundle;
    }

    private static TResource Resource<TResource>(Bundle bundle)
        where TResource : Resource =>
        bundle.Entry.Select(entry => entry.Resource).OfType<TResource>().First();

    private static DischargeIntake Accepted(Bundle bundle)
    {
        var reading = DischargeBundleReader.Read(bundle, ValueSet, FhirSamples.AsOf);
        reading.Issues.ShouldBeEmpty(string.Join(" | ", reading.Issues.Select(issue => issue.Diagnostics)));
        return reading.Intake.ShouldNotBeNull();
    }

    private static OperationOutcome.IssueComponent Refused(Bundle bundle, IssueType type, string expression)
    {
        var reading = DischargeBundleReader.Read(bundle, ValueSet, FhirSamples.AsOf);

        reading.Intake.ShouldBeNull();
        var issue = reading.Issues.ShouldHaveSingleItem();
        issue.Severity.ShouldBe(OperationOutcome.IssueSeverity.Error);
        issue.Code.ShouldBe(type);
        issue.Expression.ShouldBe([expression]);
        issue.Diagnostics.ShouldNotBeNullOrWhiteSpace();
        return issue;
    }
}
