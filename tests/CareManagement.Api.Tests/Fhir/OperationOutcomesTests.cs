using System.Text;
using CareManagement.Api.Features.Fhir;
using Hl7.Fhir.Model;
using Microsoft.AspNetCore.Http;
using IssueType = Hl7.Fhir.Model.OperationOutcome.IssueType;

namespace CareManagement.Api.Tests.Fhir;

/// <summary>How the facade turns the Firely SDK's issues and ASP.NET Core's problems into <c>OperationOutcome</c> issues.</summary>
public sealed class OperationOutcomesTests
{
    [Theory]
    [InlineData(
        "string '2020-13-01' is not a correct literal for a date. At Bundle.entry[0].resource.birthDate, line 1, position 186.",
        "Bundle.entry[0].resource.birthDate",
        "string '(value withheld)' is not a correct literal for a date.")]
    [InlineData(
        "Found unknown element 'nickname'. At Bundle.entry[0].resource.nickname, line 1, position 193.",
        "Bundle.entry[0].resource.nickname",
        "Found unknown element 'nickname'.")]
    [InlineData(
        "Element 'Bundle.entry[1].resource.class' with minimum cardinality 1 must be present. At Bundle.entry[1].resource.class, line 1, position 9.",
        "Bundle.entry[1].resource.class",
        "Element 'Bundle.entry[1].resource.class' with minimum cardinality 1 must be present.")]
    [InlineData("Value 'Jane' is not valid.", null, "Value '(value withheld)' is not valid.")]
    public void AParserMessage_KeepsElementNames_AndWithholdsValues(string message, string? path, string expected) =>
        OperationOutcomes.WithoutValues(message, path).ShouldBe(expected);

    [Fact]
    public void TheParsersIssues_BecomeErrorsAtTheirElement_WithoutTheValuesSent()
    {
        var evaluation = FhirJson.Read(Encoding.UTF8.GetBytes("""
            {"resourceType":"Bundle","type":"transaction","entry":[{"fullUrl":"urn:uuid:0b6f6c1e-3a52-4d0e-9f2a-6d1c8e4b7a01",
             "resource":{"resourceType":"Patient","birthDate":"1980-13-45","nickname":"Jay"},"request":{"method":"POST","url":"Patient"}}]}
            """));

        evaluation.Resource.ShouldBeNull();
        evaluation.Issues.Count.ShouldBe(2);
        var date = evaluation.Issues.Single(issue => issue.Expression.Contains("Bundle.entry[0].resource.birthDate"));
        date.Code.ShouldBe(IssueType.Value);
        date.Diagnostics.ShouldNotBeNull().ShouldNotContain("1980-13-45");
        var unknown = evaluation.Issues.Single(issue => issue.Expression.Contains("Bundle.entry[0].resource.nickname"));
        unknown.Diagnostics.ShouldNotBeNull().ShouldContain("'nickname'");
        unknown.Diagnostics.ShouldNotContain("Jay");
        evaluation.Issues.ShouldAllBe(issue => issue.Severity == OperationOutcome.IssueSeverity.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[1, 2]")]
    [InlineData("\"Bundle\"")]
    [InlineData("<Bundle xmlns=\"http://hl7.org/fhir\"/>")]
    public void ABodyThatIsNotAJsonObject_IsAStructureIssue(string body)
    {
        var evaluation = FhirJson.Read(Encoding.UTF8.GetBytes(body));

        evaluation.Resource.ShouldBeNull();
        evaluation.Issues.ShouldHaveSingleItem().Code.ShouldBe(IssueType.Structure);
    }

    [Fact]
    public void ABodyNestedDeeperThanTheJsonLimit_IsAStructureIssue()
    {
        var body = string.Concat(Enumerable.Repeat("{\"a\":", 100)) + "1" + new string('}', 100);

        var evaluation = FhirJson.Read(Encoding.UTF8.GetBytes(body));

        evaluation.Resource.ShouldBeNull();
        evaluation.Issues.ShouldHaveSingleItem().Code.ShouldBe(IssueType.Structure);
    }

    [Theory]
    [InlineData(StatusCodes.Status400BadRequest, IssueType.Invalid)]
    [InlineData(StatusCodes.Status401Unauthorized, IssueType.Login)]
    [InlineData(StatusCodes.Status403Forbidden, IssueType.Forbidden)]
    [InlineData(StatusCodes.Status404NotFound, IssueType.NotFound)]
    [InlineData(StatusCodes.Status405MethodNotAllowed, IssueType.NotSupported)]
    [InlineData(StatusCodes.Status409Conflict, IssueType.Conflict)]
    [InlineData(StatusCodes.Status413PayloadTooLarge, IssueType.TooCostly)]
    [InlineData(StatusCodes.Status415UnsupportedMediaType, IssueType.NotSupported)]
    [InlineData(StatusCodes.Status422UnprocessableEntity, IssueType.Processing)]
    [InlineData(StatusCodes.Status429TooManyRequests, IssueType.Throttled)]
    [InlineData(StatusCodes.Status500InternalServerError, IssueType.Exception)]
    [InlineData(StatusCodes.Status503ServiceUnavailable, IssueType.Transient)]
    public void AnHttpStatus_HasItsIssueType(int status, IssueType type) =>
        OperationOutcomes.IssueTypeFor(status).ShouldBe(type);

    [Fact]
    public void AValidationProblem_BecomesOneIssuePerMessage()
    {
        var problem = new HttpValidationProblemDetails(new Dictionary<string, string[]>
        {
            ["Idempotency-Key"] = ["The Idempotency-Key header must be a single value."],
        })
        { Status = StatusCodes.Status400BadRequest };

        var issue = OperationOutcomes.FromProblem(problem, StatusCodes.Status400BadRequest).Issue.ShouldHaveSingleItem();

        issue.Code.ShouldBe(IssueType.Invalid);
        issue.Diagnostics.ShouldBe("Idempotency-Key: The Idempotency-Key header must be a single value.");
    }
}
