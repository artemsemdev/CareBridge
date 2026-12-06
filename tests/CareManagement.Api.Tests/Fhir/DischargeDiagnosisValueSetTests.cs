using CareManagement.Api.Features.Fhir;
using CareManagement.Api.Features.FhirIntake;
using CareManagement.Domain.Cases;
using CareManagement.Domain.Templates;

namespace CareManagement.Api.Tests.Fhir;

/// <summary>The embedded value set of FHIR intake: valid R4, ICD-10-CM codes the domain accepts, every template reachable.</summary>
public sealed class DischargeDiagnosisValueSetTests
{
    private static readonly DischargeDiagnosisValueSet ValueSet = DischargeDiagnosisValueSet.Load();

    [Fact]
    public void TheValueSet_LoadsAsR4_WithItsCanonicalUrlAndVersion()
    {
        ValueSet.Url.ShouldBe("https://carebridge.example/fhir/ValueSet/discharge-diagnoses");
        ValueSet.Version.ShouldBe("1");
        ValueSet.Codes.ShouldNotBeEmpty();
        ValueSet.Codes.ShouldAllBe(code => code.System == FhirConventions.Icd10CmSystem);
    }

    [Fact]
    public void EveryCode_IsADiagnosisCodeTheDomainAccepts_InItsNormalForm()
    {
        foreach (var (_, code) in ValueSet.Codes)
        {
            var created = DiagnosisCode.Create(code);
            created.Value.ShouldBeOfType<DiagnosisCode>().Value.ShouldBe(code, $"{code} is stored as written");
        }
    }

    [Fact]
    public void EveryCarePlanTemplate_IsReachableFromTheValueSet()
    {
        var catalog = CarePlanTemplateCatalog.LoadEmbedded();
        var reached = ValueSet.Codes
            .Select(code => catalog.SelectFor(DiagnosisCode.Create(code.Code).Value.ShouldBeOfType<DiagnosisCode>()).Reference.Code)
            .ToHashSet(StringComparer.Ordinal);

        reached.ShouldBe(catalog.LatestTemplates.Select(template => template.Reference.Code), ignoreOrder: true);
    }

    [Theory]
    [InlineData(FhirConventions.Icd10CmSystem, "I50.9", true)]
    [InlineData(FhirConventions.Icd10CmSystem, "i50.9", false)]
    [InlineData(FhirConventions.Icd10CmSystem, "I509", false)]
    [InlineData(FhirConventions.Icd10CmSystem, "R69", false)]
    [InlineData("http://hl7.org/fhir/sid/icd-10", "I50.9", false)]
    [InlineData(null, "I50.9", false)]
    [InlineData(FhirConventions.Icd10CmSystem, null, false)]
    public void Membership_IsAnExactMatchOfSystemAndCode(string? system, string? code, bool member) =>
        ValueSet.Contains(system, code).ShouldBe(member);
}
