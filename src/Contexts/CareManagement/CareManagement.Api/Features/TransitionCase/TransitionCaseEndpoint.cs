using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Validation;
using CareManagement.Api.Features.Shared;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CareManagement.Api.Features.TransitionCase;

/// <summary>The request body of <c>POST /api/v1/cases/{id}:transition</c>.</summary>
/// <param name="Action">What to do with the case.</param>
/// <param name="Reason">Why follow-up is paused; required for <c>putOnHold</c>, refused otherwise.</param>
/// <param name="Outcome">Why the case is closed; required for <c>close</c>, refused otherwise.</param>
internal sealed partial record TransitionCaseRequest(
    [property: Description("The transition: putOnHold (Active to OnHold, with a reason), resume (OnHold to Active), close (Open, Active or OnHold to Closed, with an outcome; cancels the care plan) or markReadmitted (Active or OnHold to Readmitted; cancels the care plan).")]
    [Required]
    [AllowedValues(TransitionCaseRequest.PutOnHold, TransitionCaseRequest.Resume, TransitionCaseRequest.Close, TransitionCaseRequest.MarkReadmitted)]
    string? Action,
    [property: Description("Why follow-up is paused: 1 to 500 characters. Required for putOnHold and refused for the other actions.")]
    string? Reason = null,
    [property: Description("Why the case is closed: goalsMet, patientDeclined, careTransferred, lostToFollowUp or administrativeClosure. Required for close and refused for the other actions.")]
    string? Outcome = null)
{
    /// <summary>The <c>putOnHold</c> action.</summary>
    public const string PutOnHold = "putOnHold";

    /// <summary>The <c>resume</c> action.</summary>
    public const string Resume = "resume";

    /// <summary>The <c>close</c> action.</summary>
    public const string Close = "close";

    /// <summary>The <c>markReadmitted</c> action.</summary>
    public const string MarkReadmitted = "markReadmitted";
}

/// <summary>
/// Maps <c>POST /api/v1/cases/{id}:transition</c>: changes the status of a case under optimistic concurrency. The
/// <c>If-Match</c> header is required (<c>428</c> without it) and must be the case's current <c>ETag</c> (<c>412</c>
/// otherwise). A transition the case's status does not allow is a <c>409</c>. Closing the case or marking the patient
/// readmitted cancels its care plan in the same transaction (<c>CaseLifecyclePolicy</c>).
/// </summary>
/// <remarks>
/// The route is a complex segment, <c>{id:guid}:transition</c>: the custom-method style of resource-oriented APIs
/// (AIP-136), which ASP.NET Core routing matches as a parameter followed by the literal <c>:transition</c>.
/// </remarks>
internal sealed class TransitionCaseEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/{id:guid}:transition", Handle)
            .WithName("TransitionCase")
            .WithSummary("Change the status of a case")
            .WithDescription(
                "Puts the case on hold, resumes it, closes it with an outcome or marks the patient readmitted. Requires "
                + "If-Match with the case's ETag: 428 without it, 412 when the case changed since it was read. A transition "
                + "the current status does not allow is a 409. Closing or readmitting cancels the care plan.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireIfMatch()
            .AddOpenApiOperationTransformer(CaseApiExamples.TransitionCase);

    private static async Task<Results<Ok<CaseResponse>, ProblemHttpResult>> Handle(
        [Description("The case id.")][NotEmptyGuid] Guid id,
        TransitionCaseRequest request,
        TransitionCaseHandler handler,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var result = await handler.HandleAsync(id, request, httpContext.Request.CheckIfMatch, cancellationToken);
        switch (result)
        {
            case TransitionCaseResult.Transitioned transitioned:
                httpContext.Response.SetEntityTag(transitioned.Case.EntityTag);
                return TypedResults.Ok(transitioned.Case.Body);
            case TransitionCaseResult.CaseNotFound:
                return ApiProblems.NotFound($"Case {id} does not exist.");
            case TransitionCaseResult.PreconditionRequired:
                return ApiProblems.PreconditionRequired("Changing a case needs an If-Match header with the case's ETag.");
            case TransitionCaseResult.Stale stale:
                httpContext.Response.SetEntityTag(stale.CurrentEntityTag);
                return ApiProblems.PreconditionFailed(
                    $"Case {id} changed since the If-Match version was read. Read it again and repeat the change if it still applies.");
            case TransitionCaseResult.Refused refused:
                return DomainProblems.ToProblem(refused.Error);
            default:
                throw new InvalidOperationException($"Unexpected transition result {result.GetType().Name}.");
        }
    }
}
