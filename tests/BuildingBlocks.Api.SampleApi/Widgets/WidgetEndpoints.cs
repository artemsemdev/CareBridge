using System.ComponentModel.DataAnnotations;
using CareBridge.BuildingBlocks.Api.Concurrency;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Errors;
using CareBridge.BuildingBlocks.Api.Idempotency;
using CareBridge.BuildingBlocks.Api.Pagination;
using Microsoft.AspNetCore.Http.HttpResults;

namespace BuildingBlocks.Api.SampleApi.Widgets;

/// <summary>The request body of <c>POST /api/v1/widgets</c>.</summary>
internal sealed record CreateWidgetRequest(
    [Required, StringLength(50)] string? Name,
    [Required, UniqueWidgetCode] string? Code,
    [Range(1, 1000)] int Quantity);

/// <summary>The request body of <c>POST /api/v1/widgets/{number}/rename</c>.</summary>
internal sealed record RenameWidgetRequest([Required, StringLength(50)] string? Name);

/// <summary>A widget as returned by the v1 endpoints.</summary>
internal sealed record WidgetResponse(long Number, string Name, string Code, int Quantity, bool Archived)
{
    public static WidgetResponse From(Widget widget) =>
        new(widget.Number, widget.Name, widget.Code, widget.Quantity, widget.Archived);
}

/// <summary>A widget as returned by the v2 endpoints.</summary>
internal sealed record WidgetV2Response(long Number, string DisplayName);

/// <summary>An asynchronous validation rule: the widget code must not be in use (it queries the store).</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
internal sealed class UniqueWidgetCodeAttribute : AsyncValidationAttribute
{
    public UniqueWidgetCodeAttribute()
    {
        ErrorMessage = "The code is already in use.";
    }

    protected override async Task<ValidationResult?> IsValidAsync(
        object? value, ValidationContext validationContext, CancellationToken cancellationToken)
    {
        if (value is not string code || string.IsNullOrWhiteSpace(code))
        {
            return ValidationResult.Success;
        }

        var store = (WidgetStore)validationContext.GetService(typeof(WidgetStore))!;
        return await store.CodeExistsAsync(code, cancellationToken)
            ? new ValidationResult(FormatErrorMessage(validationContext.DisplayName), [validationContext.MemberName!])
            : ValidationResult.Success;
    }

    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext) =>
        throw new InvalidOperationException("UniqueWidgetCode validates asynchronously only.");
}

internal sealed class WidgetsEndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/widgets";

    public static string Tag => "Widgets";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapEndpoint<CreateWidgetEndpoint>();
        group.MapEndpoint<GetWidgetEndpoint>();
        group.MapEndpoint<ListWidgetsEndpoint>();
        group.MapEndpoint<ListArchivedWidgetsEndpoint>();
        group.MapEndpoint<ArchiveWidgetEndpoint>();
        group.MapEndpoint<RenameWidgetEndpoint>();
    }
}

internal sealed class CreateWidgetEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/", Handle)
            .WithName("CreateWidget")
            .ProducesValidationProblem()
            .WithIdempotency()
            .WithEntityTag();

    private static Created<WidgetResponse> Handle(CreateWidgetRequest request, WidgetStore store, HttpResponse response)
    {
        var widget = store.Add(request.Name!, request.Code!, request.Quantity);
        response.SetEntityTag(EntityTags.FromVersion(widget.Version));
        return TypedResults.Created($"/api/v1/widgets/{widget.Number}", WidgetResponse.From(widget));
    }
}

internal sealed class GetWidgetEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{number:long}", Handle)
            .WithName("GetWidget")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithEntityTag();

    private static Results<Ok<WidgetResponse>, ProblemHttpResult> Handle(
        [Range(1, long.MaxValue)] long number, WidgetStore store, HttpResponse response)
    {
        if (store.Find(number) is not { } widget)
        {
            return ApiProblems.NotFound($"Widget {number} does not exist.");
        }

        response.SetEntityTag(EntityTags.FromVersion(widget.Version));
        return TypedResults.Ok(WidgetResponse.From(widget));
    }
}

internal sealed class ListWidgetsEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle).WithName("ListWidgets").ProducesValidationProblem();

    private static Ok<PagedResponse<WidgetResponse>> Handle(
        string? cursor, int? pageSize, CursorPaginator paginator, WidgetStore store) =>
        TypedResults.Ok(WidgetListing.Page(cursor, pageSize, paginator, store, archived: false, scope: "widgets"));
}

internal sealed class ListArchivedWidgetsEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/archived", Handle).WithName("ListArchivedWidgets").ProducesValidationProblem();

    private static Ok<PagedResponse<WidgetResponse>> Handle(
        string? cursor, int? pageSize, CursorPaginator paginator, WidgetStore store) =>
        TypedResults.Ok(WidgetListing.Page(cursor, pageSize, paginator, store, archived: true, scope: "archived-widgets"));
}

internal static class WidgetListing
{
    public static PagedResponse<WidgetResponse> Page(
        string? cursor, int? pageSize, CursorPaginator paginator, WidgetStore store, bool archived, string scope)
    {
        var page = paginator.ParseRequest<long>(cursor, pageSize, scope);
        var rows = store.ListAfter(page.HasCursor ? page.After : null, archived, page.FetchSize);
        var widgets = rows.Select(WidgetResponse.From).ToList();
        return paginator.ToPage(widgets, page, widget => widget.Number);
    }
}

internal sealed class ArchiveWidgetEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/{number:long}/archive", Handle)
            .WithName("ArchiveWidget")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithIdempotency(required: true);

    private static Results<Ok<WidgetResponse>, ProblemHttpResult> Handle(long number, WidgetStore store)
    {
        if (store.Find(number) is not { } widget)
        {
            return ApiProblems.NotFound($"Widget {number} does not exist.");
        }

        if (widget.Archived)
        {
            return ApiProblems.Conflict($"Widget {number} is already archived.");
        }

        widget.Archived = true;
        return TypedResults.Ok(WidgetResponse.From(widget));
    }
}

/// <summary>An optimistic-concurrency update: <c>If-Match</c> is required and must name the widget's current version.</summary>
internal sealed class RenameWidgetEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapPost("/{number:long}/rename", Handle)
            .WithName("RenameWidget")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireIfMatch();

    private static Results<Ok<WidgetResponse>, ProblemHttpResult> Handle(
        long number, RenameWidgetRequest request, WidgetStore store, HttpContext httpContext)
    {
        if (store.Find(number) is not { } widget)
        {
            return ApiProblems.NotFound($"Widget {number} does not exist.");
        }

        var current = EntityTags.FromVersion(widget.Version);
        if (httpContext.Request.CheckIfMatch(current) is not IfMatchResult.Matched)
        {
            httpContext.Response.SetEntityTag(current);
            return ApiProblems.PreconditionFailed($"Widget {number} changed since it was read.");
        }

        widget.Rename(request.Name!);
        httpContext.Response.SetEntityTag(EntityTags.FromVersion(widget.Version));
        return TypedResults.Ok(WidgetResponse.From(widget));
    }
}

internal sealed class WidgetsV2EndpointGroup : IEndpointGroup
{
    public static string RoutePrefix => "/widgets";

    public static string Tag => "Widgets";

    public static void MapEndpoints(RouteGroupBuilder group) => group.MapEndpoint<GetWidgetV2Endpoint>();
}

internal sealed class GetWidgetV2Endpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/{number:long}", Handle)
            .WithName("GetWidgetV2")
            .ProducesProblem(StatusCodes.Status404NotFound);

    private static Results<Ok<WidgetV2Response>, ProblemHttpResult> Handle(long number, WidgetStore store) =>
        store.Find(number) is { } widget
            ? TypedResults.Ok(new WidgetV2Response(widget.Number, $"{widget.Name} ({widget.Code})"))
            : ApiProblems.NotFound($"Widget {number} does not exist.");
}

internal sealed class DiagnosticsEndpointGroup : IEndpointGroup
{
    /// <summary>A message that must never reach a client outside Development.</summary>
    public const string SecretLookingMessage = "Synthetic failure: internal detail that must not leak";

    public static string RoutePrefix => "/diagnostics";

    public static string Tag => "Diagnostics";

    public static void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/failure", string () => throw new InvalidOperationException(SecretLookingMessage))
            .WithName("Fail")
            .ExcludeFromDescription();

        // A database that is restarting: the driver's transient failure, wrapped as EF Core and Wolverine wrap it.
        group.MapGet("/database-unavailable", string () => throw new InvalidOperationException(
                "Saving failed.", new SyntheticDatabaseException(SecretLookingMessage)))
            .WithName("FailDatabase")
            .ExcludeFromDescription();
    }
}

/// <summary>A transient database failure, as a driver reports a server that is restarting.</summary>
/// <param name="message">The message.</param>
internal sealed class SyntheticDatabaseException(string message) : System.Data.Common.DbException(message)
{
    public override bool IsTransient => true;
}
