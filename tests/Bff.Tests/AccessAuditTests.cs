using System.Net;
using System.Text;
using Bff.Tests.Infrastructure;
using CareBridge.Bff.AccessAudit;
using CareBridge.BuildingBlocks.Security;
using CareBridge.BuildingBlocks.Testing.Auth;

namespace Bff.Tests;

/// <summary>
/// The access audit of case-scoped reads (#85), through the real BFF pipeline: which proxied reads publish
/// <c>PatientRecordAccessed</c>, with what, and which do not. Service Bus is replaced by a recorder; the wire format is
/// <see cref="AccessEventWireFormatTests"/>, the route table against the APIs' contracts <see cref="AuditedReadsTests"/>.
/// </summary>
public sealed class AccessAuditTests(AccessAuditHost host) : IClassFixture<AccessAuditHost>
{
    [Fact]
    public async Task OpeningACase_PublishesTheReaderTheCaseTheRouteTemplateAndThePurpose()
    {
        using var session = await host.Factory.SignInAsync(Personas.DrLee);
        var caseId = Guid.CreateVersion7();
        var before = DateTimeOffset.UtcNow;

        using var response = await session.Browser.GetApiAsync($"/api/care-management/v1/cases/{caseId}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var published = (await host.Published.WaitForAsync(caseId)).ShouldHaveSingleItem();
        published.Body.CaseId.ShouldBe(caseId);
        published.Body.AccessedByUserId.ShouldBe(SubjectUserIds.FromSubject(Personas.DrLee.Subject));
        published.Body.RouteKey.ShouldBe("/api/care-management/v1/cases/{caseId}");
        published.Body.PurposeCode.ShouldBe(AccessPurposes.Treatment);
        published.Body.AccessedAt.ShouldBeInRange(before, DateTimeOffset.UtcNow);
        published.EventId.Version.ShouldBe(7, "time-ordered, like the outbox's event ids");
        published.TraceParent.ShouldNotBeNull().ShouldMatch("^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$");
    }

    [Theory]
    [InlineData("/api/care-management/v1/cases/{0}", "/api/care-management/v1/cases/{caseId}")]
    [InlineData("/api/care-management/v1/cases/{0}/care-plan", "/api/care-management/v1/cases/{caseId}/care-plan")]
    [InlineData("/api/monitoring/v1/cases/{0}/observations?pageSize=20", "/api/monitoring/v1/cases/{caseId}/observations")]
    [InlineData("/api/monitoring/v1/alerts?caseId={0}&status=open", "/api/monitoring/v1/alerts?caseId={caseId}")]
    [InlineData("/api/coordination/v1/tasks?status=open&caseId={0}", "/api/coordination/v1/tasks?caseId={caseId}")]
    [InlineData("/api/monitoring/v1/alerts:summarize?caseId={0}", "/api/monitoring/v1/alerts:summarize?caseId={caseId}")]
    [InlineData("/api/coordination/v1/tasks:summarize?caseId={0}", "/api/coordination/v1/tasks:summarize?caseId={caseId}")]
    [InlineData("/api/coordination/v1/appointments?caseId={0}", "/api/coordination/v1/appointments?caseId={caseId}")]
    [InlineData("/api/insights/v1/insights/cases/{0}/timeline", "/api/insights/v1/insights/cases/{caseId}/timeline")]
    [InlineData("/fhir/r4/CarePlan?patient:identifier=https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fcase%7C{0}", "/fhir/r4/CarePlan?patient:identifier={caseId}")]
    [InlineData("/fhir/r4/Task?_count=10&patient:identifier=https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fcase%7C{0}", "/fhir/r4/Task?patient:identifier={caseId}")]
    [InlineData("/fhir/r4/Observation?patient:identifier=https%3A%2F%2Fcarebridge.example%2Ffhir%2Fsid%2Fcase%7C{0}&cursor=abc", "/fhir/r4/Observation?patient:identifier={caseId}")]
    public async Task EveryAuditedRoute_PublishesItsTemplate_NeverTheUrlAsSent(string path, string routeKey)
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        var caseId = Guid.CreateVersion7();

        using var response = await session.Browser.GetApiAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, path, caseId));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var published = (await host.Published.WaitForAsync(caseId)).ShouldHaveSingleItem();
        published.Body.RouteKey.ShouldBe(routeKey);
        published.Body.RouteKey.ShouldNotContain(caseId.ToString());
        published.Body.RouteKey.ShouldNotContain("status");
        published.Body.RouteKey.ShouldNotContain("pageSize");
        published.Body.RouteKey.ShouldNotContain("_count");
        published.Body.RouteKey.ShouldNotContain("cursor");
        published.Body.RouteKey.ShouldNotContain("carebridge.example");
    }

    [Fact]
    public async Task TheReadsOfOneVisit_AreOneEvent_PerUserAndCase()
    {
        // Opening a case reads it, its plan, its lists and its timeline; the SPA re-reads them. One record per window.
        using var drLee = await host.Factory.SignInAsync(Personas.DrLee);
        using var omar = await host.Factory.SignInAsync(Personas.Omar);
        var caseId = Guid.CreateVersion7();

        foreach (var path in VisitOf(caseId))
        {
            using var read = await drLee.Browser.GetApiAsync(path);
            read.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var again = await drLee.Browser.GetApiAsync($"/api/care-management/v1/cases/{caseId}"))
        {
            again.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        // Another user's read of the same case is their own access, with their own purpose.
        using (var byOmar = await omar.Browser.GetApiAsync($"/api/care-management/v1/cases/{caseId}/care-plan"))
        {
            byOmar.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var published = await host.Published.WaitForAsync(caseId, count: 2);
        await BarrierAsync(drLee);
        published = host.Published.Of(caseId);
        published.Count.ShouldBe(2);
        published[0].Body.AccessedByUserId.ShouldBe(SubjectUserIds.FromSubject(Personas.DrLee.Subject));
        published[0].Body.RouteKey.ShouldBe("/api/care-management/v1/cases/{caseId}", "the first read of the window");
        published[1].Body.AccessedByUserId.ShouldBe(SubjectUserIds.FromSubject(Personas.Omar.Subject));
        published[1].Body.PurposeCode.ShouldBe(AccessPurposes.Operations);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(500)]
    public async Task ADeniedMissingOrFailedRead_IsNotAnAccess(int status)
    {
        using var session = await host.Factory.SignInAsync(Personas.DrLee);
        var caseId = Guid.CreateVersion7();

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"/api/care-management/v1/cases/{caseId}", UriKind.Relative));
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add(EchoApi.StatusHeader, status.ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var response = await session.Browser.SendAsync(request, TestContext.Current.CancellationToken);

        ((int)response.StatusCode).ShouldBe(status);
        await BarrierAsync(session);
        host.Published.Of(caseId).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("GET", "/api/coordination/v1/tasks")]
    [InlineData("GET", "/api/coordination/v1/tasks?assignee=me")]
    [InlineData("GET", "/api/care-management/v1/cases?pageSize=20")]
    [InlineData("GET", "/api/monitoring/v1/alerts?caseId=not-a-uuid")]
    [InlineData("GET", "/api/monitoring/v1/alerts?caseId=00000000-0000-0000-0000-000000000000")]
    [InlineData("GET", "/api/care-management/v1/cases/not-a-uuid")]
    [InlineData("GET", "/api/coordination/v1/tasks/{0}")]
    [InlineData("GET", "/api/monitoring/v1/cases/{0}/observations/extra")]
    [InlineData("GET", "/api/audit/v1/audit-records?caseId={0}")]
    [InlineData("GET", "/api/audit/v1/audit-records:export?caseId={0}")]
    [InlineData("POST", "/api/care-management/v1/cases/{0}:transition")]
    [InlineData("POST", "/api/coordination/v1/tasks?caseId={0}")]
    [InlineData("GET", "/fhir/r4/CarePlan/{0}")]
    [InlineData("GET", "/fhir/r4/Task/{0}")]
    [InlineData("GET", "/fhir/r4/Observation/{0}")]
    [InlineData("GET", "/fhir/r4/Observation?caseId={0}")]
    public async Task ListsWithoutACase_ItemReads_TheAuditLog_AndWrites_AreNotAudited(string method, string path)
    {
        using var session = await host.Factory.SignInAsync(Personas.Omar);
        var caseId = Guid.CreateVersion7();

        using var response = await session.Browser.SendApiAsync(
            new HttpMethod(method),
            string.Format(System.Globalization.CultureInfo.InvariantCulture, path, caseId),
            method == "POST" ? new StringContent("{}", Encoding.UTF8, "application/json") : null);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await BarrierAsync(session);
        host.Published.Of(caseId).ShouldBeEmpty();
        host.Published.Of(Guid.Empty).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/API/Care-Management/V1/Cases/{0}")]
    [InlineData("/api/care-management/v1/cases/{0}/")]
    [InlineData("/api/care-management//v1/cases/{0}")]
    [InlineData("/api/care-management/v1/cases/{1}")]
    [InlineData("/api/coordination/v1/tasks?CASEID={0}")]
    public async Task TheSpellingOfARead_DoesNotAvoidTheAudit(string path)
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        var caseId = Guid.CreateVersion7();

        using var response = await session.Browser.GetApiAsync(
            string.Format(System.Globalization.CultureInfo.InvariantCulture, path, caseId, caseId.ToString("N").ToUpperInvariant()));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await host.Published.WaitForAsync(caseId)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task AListFilteredOnSeveralCases_AuditsEachOfThem()
    {
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();

        using var response = await session.Browser.GetApiAsync($"/api/coordination/v1/tasks?caseId={first}&caseId={second}&caseId={first}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await host.Published.WaitForAsync(first)).ShouldHaveSingleItem();
        (await host.Published.WaitForAsync(second)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task AnAnonymousRead_IsRefused_AndNotAudited()
    {
        using var browser = host.Factory.CreateBrowser();
        var caseId = Guid.CreateVersion7();

        using var response = await browser.GetApiAsync($"/api/care-management/v1/cases/{caseId}");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using var session = await host.Factory.SignInAsync(Personas.Cora);
        await BarrierAsync(session);
        host.Published.Of(caseId).ShouldBeEmpty();
    }

    private static string[] VisitOf(Guid caseId) =>
    [
        $"/api/care-management/v1/cases/{caseId}",
        $"/api/care-management/v1/cases/{caseId}/care-plan",
        $"/api/monitoring/v1/cases/{caseId}/observations",
        $"/api/monitoring/v1/alerts?caseId={caseId}",
        $"/api/coordination/v1/tasks?caseId={caseId}",
        $"/api/coordination/v1/appointments?caseId={caseId}",
        $"/api/insights/v1/insights/cases/{caseId}/timeline",
    ];

    /// <summary>
    /// Waits until an audited read sent after the request under test has been published: the BFF publishes after proxying,
    /// so a test that expects no event first lets the requests before it finish.
    /// </summary>
    private async Task BarrierAsync(SignedInBrowser session)
    {
        var marker = Guid.CreateVersion7();
        using var response = await session.Browser.GetApiAsync($"/api/care-management/v1/cases/{marker}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        await host.Published.WaitForAsync(marker);
    }
}
