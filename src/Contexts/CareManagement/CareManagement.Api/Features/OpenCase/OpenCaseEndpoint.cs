using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Idempotency;
using CareManagement.Api.Features.Shared;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CareManagement.Api.Features.OpenCase;

/// <summary>
/// The request body of <c>POST /api/v1/cases</c>. The three fields are required here; their formats and ranges are the
/// domain's, checked in <c>OpenCaseValidator.cs</c>.
/// </summary>
/// <param name="PatientRef">The synthetic patient reference.</param>
/// <param name="PrimaryDiagnosis">The primary diagnosis.</param>
/// <param name="DischargeDate">The discharge date.</param>
/// <param name="Id">The case id the client chose, or <see langword="null"/> for a generated one.</param>
internal sealed partial record OpenCaseRequest(
    [property: Description("The synthetic patient reference: PT- and 6 to 10 digits, for example PT-000123. Never a name or medical record number.")]
    [Required]
    string? PatientRef,
    [property: Description("The primary diagnosis, an ICD-10-CM code such as I50.9 (the undotted I509 is accepted too).")]
    [Required]
    string? PrimaryDiagnosis,
    [property: Description("The discharge date: today or up to 365 days ago.")]
    [Required]
    DateOnly? DischargeDate,
    [property: Description("Optional: the id of the new case, chosen by the client, for example the synthetic data generator's fixed demo ids. Omit it for a generated one. 409 when a case has it already.")]
    Guid? Id = null);

/// <summary>
/// Maps <c>POST /api/v1/cases</c>: intake. Opens the case, selects its care-plan template and activates the plan, in one
/// transaction, so the new case is Active. Returns <c>201</c> with <c>Location</c>, <c>ETag</c> and the case. An
/// <c>Idempotency-Key</c> header makes retries safe: a repeat replays the first response, <c>ETag</c> included.
/// </summary>
internal sealed class OpenCaseEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", Handle)
            .WithName("OpenCase")
            .WithSummary("Open a case at intake")
            .WithDescription(
                "Opens a post-discharge case, selects the care-plan template for its primary diagnosis and activates the "
                + "plan, in one transaction: the new case is active and its milestones are scheduled from the discharge "
                + "date. Send an Idempotency-Key so that a retry does not open a second case. A client may choose the case id "
                + "(id); a taken id is a 409.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithIdempotency()
            .WithEntityTag()
            .AddOpenApiOperationTransformer(CaseApiExamples.OpenCase);

    private static async Task<Results<Created<CaseResponse>, ProblemHttpResult>> Handle(
        OpenCaseRequest request,
        OpenCaseHandler handler,
        HttpResponse response,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(request, cancellationToken);
        if (result.Value is not CaseRepresentation opened)
        {
            return DomainProblems.ToProblem(result.Error!);
        }

        response.SetEntityTag(opened.EntityTag);
        return TypedResults.Created($"/api/v1/cases/{opened.Body.Id}", opened.Body);
    }
}
