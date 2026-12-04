using System.ComponentModel;
using CareBridge.BuildingBlocks.Api.Endpoints;
using CareBridge.BuildingBlocks.Api.Pagination;
using CareBridge.BuildingBlocks.Data.Conventions;
using Coordination.Api.Features.ListTasks;
using Coordination.Api.Features.Shared;
using Coordination.Api.Infrastructure.Persistence;
using Coordination.Domain.Appointments;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Coordination.Api.Features.ListAppointments;

/// <summary>The validated filters of the appointment list; an empty list means no filter on that field.</summary>
/// <param name="CaseId">The case, or <see langword="null"/> for every case.</param>
/// <param name="Statuses">The statuses to include.</param>
/// <param name="Types">The appointment types to include.</param>
/// <param name="From">Only appointments that start at or after this instant.</param>
/// <param name="To">Only appointments that start before this instant.</param>
internal sealed record AppointmentListFilter(
    Guid? CaseId,
    IReadOnlyList<AppointmentStatus> Statuses,
    IReadOnlyList<AppointmentType> Types,
    DateTimeOffset? From,
    DateTimeOffset? To);

/// <summary>
/// Maps <c>GET /api/v1/appointments</c>: appointments in pages (cursor pagination, API conventions section 7), in the order
/// they start, the id breaking ties. A case's appointments (<c>caseId</c>), a day's or a week's (<c>from</c>, <c>to</c>),
/// or both. Filters combine with AND, and the repeatable ones (<c>status</c>, <c>type</c>) with OR among their values.
/// Every item carries its <c>etag</c>. A filter that is not valid is a <c>400</c> validation problem on that parameter.
/// </summary>
internal sealed class ListAppointmentsEndpoint : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder group) =>
        group.MapGet("/", Handle)
            .WithName("ListAppointments")
            .WithSummary("List appointments")
            .WithDescription(
                "Returns appointments one page at a time in the order they start; the id breaks ties. Pass nextCursor as "
                + "cursor for the next page. Filter by case, by a time range of the start (from inclusive, to exclusive), "
                + "or both; status and type can be repeated and match any of their values. A client that changes the "
                + "filters starts again from the first page.")
            .ProducesValidationProblem()
            .AddOpenApiOperationTransformer(AppointmentApiExamples.ListAppointments);

    private static async Task<Results<Ok<PagedResponse<AppointmentResponse>>, ProblemHttpResult>> Handle(
        [Description("Only the appointments of this case.")] Guid? caseId,
        [Description("Only appointments in these statuses: proposed, booked, completed, canceled, noShow. Repeat the parameter for several: status=proposed&status=booked.")] string[]? status,
        [Description("Only appointments of these types: followUp, labWork, specialist. Repeat the parameter for several.")] string[]? type,
        [Description("Only appointments that start at or after this instant (RFC 3339, for example 2026-12-07T00:00:00Z).")] DateTimeOffset? from,
        [Description("Only appointments that start before this instant (RFC 3339). Must be after from.")] DateTimeOffset? to,
        [Description("The nextCursor of the previous page. Omit it for the first page.")] string? cursor,
        [Description("Items per page, 1 to 100. Default 25.")] int? pageSize,
        ListAppointmentsHandler handler,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var statuses = ListTasksEndpoint.Parse<AppointmentStatus>(status, "status", errors);
        var types = ListTasksEndpoint.Parse<AppointmentType>(type, "type", errors);
        if (caseId == Guid.Empty)
        {
            errors["caseId"] = ["The caseId must not be the empty GUID."];
        }

        if (from is { } start && to is { } end && end <= start)
        {
            errors["to"] = ["The end of the range (to) must be after its start (from)."];
        }

        if (errors.Count > 0)
        {
            return DomainProblems.Validation(errors);
        }

        var filter = new AppointmentListFilter(caseId, statuses, types, from, to);
        return TypedResults.Ok(await handler.HandleAsync(filter, cursor, pageSize, cancellationToken));
    }
}

/// <summary>
/// Reads one page of appointments with keyset pagination in the order they start: the start ascending, then the id
/// ascending, which the indexes <c>ix_appointments_schedule</c> (every case) and <c>ix_appointments_case_id_schedule</c>
/// (one case) serve. The cursor holds the last item's start and id, so the next page starts right after it without an
/// offset. The filters are not part of the cursor: a client that changes them starts again from the first page.
/// </summary>
/// <param name="db">The context.</param>
/// <param name="paginator">Parses and issues cursors.</param>
/// <param name="clock">The clock: what overdue means now.</param>
internal sealed class ListAppointmentsHandler(CoordinationDbContext db, CursorPaginator paginator, TimeProvider clock)
{
    /// <summary>The cursor scope: a cursor of another listing is refused.</summary>
    public const string CursorScope = "coordination.appointments";

    public async Task<PagedResponse<AppointmentResponse>> HandleAsync(
        AppointmentListFilter filter,
        string? cursor,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        // An invalid cursor or page size throws InvalidPageRequestException: a 400 validation problem on that parameter.
        var page = paginator.ParseRequest<AppointmentCursor>(cursor, pageSize, CursorScope);
        var now = clock.GetUtcNow();

        var appointments = db.Appointments.AsQueryable();
        if (filter.CaseId is { } caseId)
        {
            appointments = appointments.Where(appointment => appointment.CaseId == caseId);
        }

        if (filter.Statuses.Count > 0)
        {
            var statuses = filter.Statuses;
            appointments = appointments.Where(appointment => statuses.Contains(appointment.Status));
        }

        if (filter.Types.Count > 0)
        {
            var types = filter.Types;
            appointments = appointments.Where(appointment => types.Contains(appointment.Type));
        }

        if (filter.From is { } from)
        {
            // timestamptz parameters must be UTC.
            var start = from.ToUniversalTime();
            appointments = appointments.Where(appointment => appointment.ScheduledAt >= start);
        }

        if (filter.To is { } to)
        {
            var end = to.ToUniversalTime();
            appointments = appointments.Where(appointment => appointment.ScheduledAt < end);
        }

        if (page is { HasCursor: true, After: { } after })
        {
            // PostgreSQL compares uuids bytewise, which Guid.CompareTo translates to.
            var at = after.ScheduledAt.ToUniversalTime();
            var id = after.Id;
            appointments = appointments.Where(appointment =>
                appointment.ScheduledAt > at || (appointment.ScheduledAt == at && appointment.Id.CompareTo(id) > 0));
        }

        // The version (xmin) is a shadow property: read it with the row instead of tracking every appointment of the page.
        var rows = await appointments
            .AsNoTracking()
            .OrderBy(appointment => appointment.ScheduledAt)
            .ThenBy(appointment => appointment.Id)
            .Take(page.FetchSize)
            .Select(appointment => new { Appointment = appointment, Version = EF.Property<uint>(appointment, ConcurrencyToken.PropertyName) })
            .ToListAsync(cancellationToken);

        return paginator.ToPage(
            rows.ConvertAll(row => AppointmentResponse.From(row.Appointment, row.Version, now)),
            page,
            item => new AppointmentCursor(item.ScheduledAt, item.Id));
    }
}

/// <summary>The keyset of the appointment order: the last item's start and id.</summary>
/// <param name="ScheduledAt">When the item starts.</param>
/// <param name="Id">The item's id.</param>
internal sealed record AppointmentCursor(DateTimeOffset ScheduledAt, Guid Id);
