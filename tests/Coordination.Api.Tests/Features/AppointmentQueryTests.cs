using CareBridge.BuildingBlocks.Testing.Auth;
using CareBridge.BuildingBlocks.Testing.Categories;
using Coordination.Api.Features.Shared;
using Coordination.Api.Tests.Infrastructure;

namespace Coordination.Api.Tests.Features;

/// <summary>
/// <c>GET /api/v1/appointments</c>: start-time order (then id), the case, status, type and date-range filters, and cursor
/// pages that never skip or repeat an appointment. Each test works on cases of its own; the date-range tests use a time
/// window no other test schedules in.
/// </summary>
[Collection(CoordinationApiTestGroup.Name)]
public sealed class AppointmentQueryTests(CoordinationApiFactory factory)
{
    private static readonly DateTimeOffset Day = new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddDays(3);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [IntegrationFact]
    public async Task List_ByCase_IsInStartOrder()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var late = await Create(cora, caseId, Day.AddHours(15));
        var early = await Create(cora, caseId, Day.AddHours(8));
        var middle = await Create(cora, caseId, Day.AddHours(11));
        await Create(cora, Guid.CreateVersion7(), Day.AddHours(9));

        var page = await AppointmentApi.ListAsync(cora, $"caseId={caseId}");

        page.Items.Select(appointment => appointment.Id).ShouldBe([early.Id, middle.Id, late.Id]);
        page.HasMore.ShouldBeFalse();
    }

    [IntegrationFact]
    public async Task List_InPages_ReturnsEveryAppointmentOnce_InOrder()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var created = new List<Guid>();
        for (var index = 0; index < 7; index++)
        {
            // Three start times, so the id breaks ties across page boundaries.
            created.Add((await Create(cora, caseId, Day.AddHours(9 + (index % 3)))).Id);
        }

        var expected = (await AppointmentApi.ListAsync(cora, $"caseId={caseId}&pageSize=100")).Items.Select(appointment => appointment.Id).ToList();
        var paged = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await AppointmentApi.ListAsync(cora, $"caseId={caseId}&pageSize=3" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}"));
            page.Items.Count.ShouldBeLessThanOrEqualTo(3);
            paged.AddRange(page.Items.Select(appointment => appointment.Id));
            cursor = page.HasMore ? page.NextCursor : null;
        }
        while (cursor is not null);

        paged.ShouldBe(expected);
        paged.ShouldBe(created, ignoreOrder: true);
    }

    [IntegrationFact]
    public async Task List_Filters_ByStatusAndType()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        var proposed = await Create(cora, caseId, Day.AddHours(8), "labWork");
        var booked = await AppointmentApi.ChangedAsync(cora, await Create(cora, caseId, Day.AddHours(9)), "book");
        var canceled = await AppointmentApi.ChangedAsync(cora, await Create(cora, caseId, Day.AddHours(10), "specialist"), "cancel");

        async Task<IEnumerable<Guid>> Ids(string filter) =>
            (await AppointmentApi.ListAsync(cora, $"caseId={caseId}&{filter}")).Items.Select(appointment => appointment.Id);

        (await Ids("status=proposed")).ShouldBe([proposed.Id]);
        (await Ids("status=booked&status=canceled")).ShouldBe([booked.Id, canceled.Id]);
        (await Ids("status=noShow")).ShouldBeEmpty();
        (await Ids("type=followUp")).ShouldBe([booked.Id]);
        (await Ids("type=labWork&type=specialist")).ShouldBe([proposed.Id, canceled.Id]);
        (await Ids("type=labWork&status=booked")).ShouldBeEmpty();
    }

    [IntegrationFact]
    public async Task List_ByDateRange_OverEveryCase_FromInclusive_ToExclusive()
    {
        using var cora = factory.CreateClient(Personas.Cora);

        // A window of its own: ten days out, at minutes no other test uses.
        var window = Day.AddDays(7).AddHours(3).AddMinutes(17);
        var atStart = await Create(cora, Guid.CreateVersion7(), window);
        var inside = await Create(cora, Guid.CreateVersion7(), window.AddMinutes(30));
        var atEnd = await Create(cora, Guid.CreateVersion7(), window.AddHours(1));
        var before = await Create(cora, Guid.CreateVersion7(), window.AddMinutes(-1));

        var from = Uri.EscapeDataString(window.ToString("O"));
        var to = Uri.EscapeDataString(window.AddHours(1).ToString("O"));
        var page = await AppointmentApi.ListAsync(cora, $"from={from}&to={to}");

        page.Items.Select(appointment => appointment.Id).ShouldBe([atStart.Id, inside.Id]);
        (await AppointmentApi.ListAsync(cora, $"caseId={atEnd.CaseId}&from={from}&to={to}")).Items.ShouldBeEmpty();
        (await AppointmentApi.ListAsync(cora, $"caseId={before.CaseId}&to={from}")).Items.ShouldHaveSingleItem().Id.ShouldBe(before.Id);
        (await AppointmentApi.ListAsync(cora, $"caseId={atEnd.CaseId}&from={to}")).Items.ShouldHaveSingleItem().Id.ShouldBe(atEnd.Id);
    }

    public static TheoryData<string, string> InvalidFilters => new()
    {
        { "status=done", "status" },
        { "status=Booked", "status" },
        { "type=surgery", "type" },
        { "caseId=00000000-0000-0000-0000-000000000000", "caseId" },
        { "from=2026-12-08T10:00:00Z&to=2026-12-08T10:00:00Z", "to" },
        { "from=2026-12-08T10:00:00Z&to=2026-12-08T09:00:00Z", "to" },
        { "cursor=not-a-cursor", "cursor" },
        { "pageSize=0", "pageSize" },
        { "pageSize=101", "pageSize" },
    };

    [IntegrationTheory]
    [MemberData(nameof(InvalidFilters))]
    public async Task List_InvalidFilter_Returns400OnTheParameter(string query, string parameter)
    {
        using var cora = factory.CreateClient(Personas.Cora);

        using var response = await cora.GetAsync($"/api/v1/appointments?{query}", CancellationToken);

        (await TaskApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldContain(parameter);
    }

    [IntegrationFact]
    public async Task List_ACursorOfTheTaskList_Returns400()
    {
        using var cora = factory.CreateClient(Personas.Cora);
        var caseId = Guid.CreateVersion7();
        for (var index = 0; index < 2; index++)
        {
            await TaskApi.CreateAsync(cora, TaskApi.NewTask(caseId));
        }

        var taskCursor = (await TaskApi.ListAsync(cora, $"caseId={caseId}&pageSize=1")).NextCursor.ShouldNotBeNull();

        using var response = await cora.GetAsync($"/api/v1/appointments?cursor={Uri.EscapeDataString(taskCursor)}", CancellationToken);

        (await TaskApi.ShouldBeValidationProblemAsync(response)).Keys.ShouldContain("cursor");
    }

    private static Task<AppointmentResponse> Create(HttpClient client, Guid caseId, DateTimeOffset start, string type = "followUp") =>
        AppointmentApi.CreateAsync(client, AppointmentApi.NewAppointment(caseId, start, type));
}
