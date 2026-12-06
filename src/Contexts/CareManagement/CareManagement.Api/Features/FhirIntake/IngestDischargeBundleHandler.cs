using System.Diagnostics;
using System.Globalization;
using CareManagement.Api.Features.Fhir;
using CareManagement.Api.Features.OpenCase;
using CareManagement.Api.Features.Shared;
using CareManagement.Domain.Common;
using Hl7.Fhir.Model;
using IssueType = Hl7.Fhir.Model.OperationOutcome.IssueType;

namespace CareManagement.Api.Features.FhirIntake;

/// <summary>
/// FHIR intake (#114, ADR-022): <c>POST /fhir/r4</c> and <c>POST /fhir/r4/Bundle</c> with a transaction Bundle of one
/// Patient, one Encounter and its Conditions. The steps, each with its own status:
/// <list type="number">
/// <item><description><c>415</c> unless the body is <c>application/fhir+json</c> or <c>application/json</c>; <c>413</c>
/// above <see cref="FhirConventions.MaxRequestBodyBytes"/>.</description></item>
/// <item><description><c>400</c> unless the body is a valid R4 Bundle (<see cref="FhirJson.Read"/>, the Firely SDK's strict
/// parser).</description></item>
/// <item><description><c>422</c> unless the Bundle follows the intake rules, the ICD-10-CM value set included
/// (<see cref="DischargeBundleReader"/>).</description></item>
/// <item><description>The REST API's intake use case, <see cref="OpenCaseHandler"/>: the case, its active care plan and the
/// <c>case-opened</c>, <c>case-status-changed</c> and <c>care-plan-activated</c> events in one transaction through the
/// outbox. A domain refusal is <c>409</c> (a conflict) or <c>422</c> (a value). The use case, with its database context
/// and outbox, is resolved only for a Bundle that passed the steps above, so a refused Bundle never reaches
/// either.</description></item>
/// <item><description><c>200</c> with a <c>transaction-response</c> Bundle: one entry per request entry, in order, each
/// <c>201 Created</c> with an informational outcome that says what intake kept from it.</description></item>
/// </list>
/// Every error is an <c>OperationOutcome</c>. Nothing of the Bundle is stored as a FHIR resource, and nothing of it is
/// logged.
/// </summary>
internal sealed class IngestDischargeBundleHandler(
    DischargeDiagnosisValueSet valueSet,
    TimeProvider timeProvider)
{
    /// <summary>The <c>response.status</c> of every entry of a successful transaction.</summary>
    public const string CreatedStatus = "201 Created";

    public async Task<IResult> HandleAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!FhirJson.IsJsonContentType(request.ContentType))
        {
            return FhirResults.Outcome(
                StatusCodes.Status415UnsupportedMediaType,
                IssueType.NotSupported,
                $"Send the Bundle as {FhirConventions.MediaType} (or application/json); FHIR XML is not supported.");
        }

        if (await ReadBodyAsync(request, cancellationToken) is not { } body)
        {
            return FhirResults.Outcome(
                StatusCodes.Status413PayloadTooLarge,
                IssueType.TooCostly,
                $"The Bundle may be at most {FhirConventions.MaxRequestBodyBytes.ToString(CultureInfo.InvariantCulture)} bytes.");
        }

        var evaluation = Evaluate(body, valueSet, timeProvider.GetUtcNow());
        if (evaluation.Intake is not { } intake)
        {
            return FhirResults.Outcome(evaluation.Status, evaluation.Issues);
        }

        var openCase = request.HttpContext.RequestServices.GetRequiredService<OpenCaseHandler>();
        var result = await openCase.HandleAsync(
            new OpenCaseRequest(intake.PatientRef.Value, intake.PrimaryDiagnosis.Value, intake.DischargeDate.Value),
            cancellationToken);
        return result.Value is CaseRepresentation opened
            ? FhirResults.Resource(TransactionResponse(intake, opened.Body))
            : Refused(result.Error!, intake);
    }

    /// <summary>
    /// Checks a request body without I/O: <c>400</c> unless it is a valid R4 Bundle, <c>422</c> unless the Bundle follows
    /// the intake rules, else the intake. The sample tests run every Bundle of samples/fhir through it.
    /// </summary>
    /// <param name="body">The UTF-8 JSON body.</param>
    /// <param name="valueSet">The diagnoses intake accepts.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The intake, or the status and issues that refuse the body.</returns>
    internal static BundleEvaluation Evaluate(ReadOnlySpan<byte> body, DischargeDiagnosisValueSet valueSet, DateTimeOffset now)
    {
        var read = FhirJson.Read(body);
        if (read.Resource is null)
        {
            return new BundleEvaluation(null, StatusCodes.Status400BadRequest, read.Issues);
        }

        if (read.Resource is not Bundle bundle)
        {
            return new BundleEvaluation(null, StatusCodes.Status400BadRequest, [OperationOutcomes.Error(
                IssueType.Invalid,
                "The body must be a Bundle resource: a transaction of one Patient, one Encounter and its Conditions.")]);
        }

        var reading = DischargeBundleReader.Read(bundle, valueSet, now);
        return reading.Intake is { } intake
            ? new BundleEvaluation(intake, StatusCodes.Status200OK, [])
            : new BundleEvaluation(null, StatusCodes.Status422UnprocessableEntity, reading.Issues);
    }

    /// <summary>Builds the <c>transaction-response</c> Bundle of an accepted discharge.</summary>
    /// <param name="intake">The intake.</param>
    /// <param name="opened">The case it opened.</param>
    /// <returns>The response Bundle.</returns>
    internal static Bundle TransactionResponse(DischargeIntake intake, CaseResponse opened)
    {
        var plan = opened.CarePlan;
        var planText = plan is null ? string.Empty : $", with the active care plan {plan.Id} ({plan.TemplateCode} version {plan.TemplateVersion})";
        return new Bundle
        {
            Id = Guid.NewGuid().ToString("D"),
            Type = Bundle.BundleType.TransactionResponse,
            Timestamp = opened.OpenedAt,
            Entry =
            [
                .. intake.EntryRoles.Select(role => new Bundle.EntryComponent
                {
                    Response = new Bundle.ResponseComponent
                    {
                        Status = CreatedStatus,
                        Outcome = OperationOutcomes.Information(role switch
                        {
                            DischargeEntryRole.Patient =>
                                $"Read as the patient reference {opened.PatientRef} of case {opened.Id}; no other Patient data is kept.",
                            DischargeEntryRole.Encounter =>
                                $"Opened case {opened.Id}, discharged {opened.DischargeDate:yyyy-MM-dd}{planText}.",
                            DischargeEntryRole.PrimaryCondition =>
                                $"The primary diagnosis {opened.PrimaryDiagnosis} of case {opened.Id}.",
                            _ => "Checked against the value set; a case keeps only its primary diagnosis.",
                        }),
                    },
                }),
            ],
        };
    }

    private static IResult Refused(DomainError error, DischargeIntake intake) => error switch
    {
        DomainError.ValidationFailed failed => FhirResults.Outcome(
            StatusCodes.Status422UnprocessableEntity,
            [OperationOutcomes.Error(IssueType.BusinessRule, failed.Problem, intake.Expressions.GetValueOrDefault(failed.Field))]),
        DomainError.InvalidTransition invalid => FhirResults.Outcome(
            StatusCodes.Status409Conflict,
            IssueType.Conflict,
            $"{invalid.Entity} {invalid.EntityId} is {invalid.From}; {invalid.Action} is not allowed in that status."),
        DomainError.RuleViolated violated => FhirResults.Outcome(StatusCodes.Status409Conflict, IssueType.Conflict, violated.Problem),
        DomainError.NotFound notFound => FhirResults.Outcome(
            StatusCodes.Status404NotFound,
            IssueType.NotFound,
            $"{notFound.Entity} {notFound.EntityId} does not exist."),

        // DomainError is closed (a private constructor), but the compiler cannot see that for a record hierarchy.
        _ => throw new UnreachableException($"Unknown domain error {error.GetType().Name}."),
    };

    /// <summary>Reads the body, up to the limit.</summary>
    /// <returns>The body, or <see langword="null"/> when it is larger than the limit.</returns>
    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > FhirConventions.MaxRequestBodyBytes)
        {
            return null;
        }

        using var body = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (body.Length + read > FhirConventions.MaxRequestBodyBytes)
            {
                return null;
            }

            await body.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        return body.ToArray();
    }
}

/// <summary>What <see cref="IngestDischargeBundleHandler.Evaluate"/> made of a request body.</summary>
/// <param name="Intake">The intake, when the body is a discharge Bundle that follows the rules.</param>
/// <param name="Status">The status: <c>200</c> with an intake, else <c>400</c> or <c>422</c>.</param>
/// <param name="Issues">Why the body is refused; empty with an intake.</param>
internal sealed record BundleEvaluation(DischargeIntake? Intake, int Status, IReadOnlyList<OperationOutcome.IssueComponent> Issues);
