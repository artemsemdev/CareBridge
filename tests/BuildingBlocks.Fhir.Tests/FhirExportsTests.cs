using CareBridge.BuildingBlocks.Fhir;
using CareBridge.BuildingBlocks.Security;
using CareBridge.Fhir.Validation;
using Hl7.Fhir.Model;

namespace BuildingBlocks.Fhir.Tests;

/// <summary>
/// The export's table, references and CapabilityStatement entries (#115), and the R4 validator the export tests rely on:
/// it must refuse what is not R4, or a passing validation test would prove nothing.
/// </summary>
public sealed class FhirExportsTests
{
    [Fact]
    public void TheExportedTypes_AreCarePlanTaskAndObservation_EachWithItsContextsReadPermission()
    {
        FhirExports.All.Select(resource => (resource.Type, resource.Context, resource.Permission)).ShouldBe(
        [
            ("CarePlan", "care-management", Permissions.CarePlans.Read),
            ("Task", "coordination", Permissions.Coordination.Read),
            ("Observation", "monitoring", Permissions.Observations.Read),
        ]);
    }

    [Fact]
    public void ThePatientOfACase_IsALogicalReferenceByTheCaseIdentifier()
    {
        var caseId = Guid.Parse("0190d000-0000-7000-8000-000000900001");

        var reference = FhirReferences.PatientOfCase(caseId);

        reference.Type.ShouldBe("Patient");
        reference.Reference.ShouldBeNull();
        reference.Identifier.ShouldNotBeNull().System.ShouldBe("https://carebridge.example/fhir/sid/case");
        reference.Identifier.Value.ShouldBe("0190d000-0000-7000-8000-000000900001");
    }

    [Theory]
    [InlineData("0190d000-0000-7000-8000-000000900001", true)]
    [InlineData("0190D000-0000-7000-8000-000000900001", true)]
    [InlineData("0190d00000007000800000000090000", false)]
    [InlineData("{0190d000-0000-7000-8000-000000900001}", false)]
    [InlineData("00000000-0000-0000-0000-000000000000", false)]
    [InlineData("PT-900001", false)]
    [InlineData("", false)]
    public void AFhirId_NamesACareBridgeResource_OnlyAsAGuid(string id, bool valid)
    {
        FhirIds.TryParse(id, out _).ShouldBe(valid);
    }

    [Fact]
    public void ACapabilityStatement_OfTheExportedTypes_ValidatesAgainstR4()
    {
        var statement = new CapabilityStatement
        {
            Name = "ExportTest",
            Status = PublicationStatus.Active,
            Date = "2026-12-06",
            Kind = CapabilityStatementKind.Instance,
            Implementation = new CapabilityStatement.ImplementationComponent { Description = "Test" },
            FhirVersion = FHIRVersion.N4_0_1,
            Format = ["json"],
            Rest =
            [
                new CapabilityStatement.RestComponent
                {
                    Mode = CapabilityStatement.RestfulCapabilityMode.Server,
                    Documentation = new Markdown(FhirExportCapabilities.SearchDocumentation),
                    Resource = [.. FhirExports.All.Select(FhirExportCapabilities.Resource)],
                },
            ],
        };

        R4Validator.ShouldBeValidR4(statement);
        statement.Rest[0].Resource.ShouldAllBe(resource =>
            resource.Interaction.Select(interaction => interaction.Code).SequenceEqual(new CapabilityStatement.TypeRestfulInteraction?[]
            {
                CapabilityStatement.TypeRestfulInteraction.Read,
                CapabilityStatement.TypeRestfulInteraction.SearchType,
            }));
    }

    [Theory]
    [InlineData("""{"resourceType":"Observation","code":{"text":"x"}}""")]
    [InlineData("""{"resourceType":"Task","status":"ready","intent":"wish"}""")]
    [InlineData("""{"resourceType":"CarePlan","status":"active","intent":"plan"}""")]
    [InlineData("""{"resourceType":"Observation","status":"final","code":{"text":"x"},"effectiveDateTime":"yesterday"}""")]
    public void TheValidator_RefusesWhatIsNotR4(string json)
    {
        var outcome = R4Validator.Validate(json);

        outcome.Issue.ShouldContain(issue => issue.Severity == OperationOutcome.IssueSeverity.Error, R4Validator.Describe(outcome.Issue));
    }
}
