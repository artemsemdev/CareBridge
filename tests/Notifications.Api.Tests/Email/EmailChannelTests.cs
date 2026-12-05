using Azure;
using Azure.Communication.Email;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Notifications.Api.Features.Notify;
using Notifications.Api.Infrastructure.Email;
using Notifications.Api.Tests.Infrastructure;
using Notifications.Domain.Delivery;
using Notifications.Domain.Routing;
using AcsEmailMessage = Azure.Communication.Email.EmailMessage;
using EmailMessage = Notifications.Api.Infrastructure.Email.EmailMessage;

namespace Notifications.Api.Tests.Email;

/// <summary>
/// The e-mail channel's settings and providers, without Docker: the SMTP connection string, the provider switch, the
/// Azure Communication Services sender against a recording client, and the routing defaults the host binds.
/// </summary>
[Collection(NotificationsApiTestGroup.Name)]
public sealed class EmailChannelTests(NotificationsAuthorizationFactory factory)
{
    [Theory]
    [InlineData("Endpoint=smtp://localhost:1025", "localhost", 1025, false)]
    [InlineData("Endpoint=smtp://mailpit", "mailpit", 25, false)]
    [InlineData("Endpoint=smtps://smtp.example.com:465", "smtp.example.com", 465, true)]
    [InlineData("Endpoint=smtps://smtp.example.com", "smtp.example.com", 465, true)]
    public void SmtpEndpoint_ParsesTheMailpitConnectionString(string connectionString, string host, int port, bool useTls) =>
        SmtpEndpoint.TryParse(connectionString).ShouldBe(new SmtpEndpoint(host, port, useTls));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Host=localhost")]
    [InlineData("Endpoint=https://localhost")]
    [InlineData("Endpoint=not a uri")]
    [InlineData("Endpoint=\"unclosed")]
    public void SmtpEndpoint_RefusesAnythingElse(string? connectionString) =>
        SmtpEndpoint.TryParse(connectionString).ShouldBeNull();

    [Fact]
    public void Options_Smtp_NeedTheConnectionString()
    {
        var options = new EmailOptions();

        options.Validate("Endpoint=smtp://localhost:1025").ShouldBeEmpty();
        options.Validate(null).ShouldHaveSingleItem().ShouldContain("ConnectionStrings:mailpit");
    }

    [Fact]
    public void Options_AzureCommunicationServices_NeedAnHttpsEndpoint_AndNoConnectionString()
    {
        var options = new EmailOptions { Provider = EmailProvider.AzureCommunicationServices };

        options.Validate(null).ShouldHaveSingleItem().ShouldContain("AzureCommunicationServices:Endpoint is not an https URL");
        options.AzureCommunicationServices.Endpoint = "http://cb-dev-acs.unitedstates.communication.azure.com";
        options.Validate(null).ShouldHaveSingleItem();
        options.AzureCommunicationServices.Endpoint = "https://cb-dev-acs.unitedstates.communication.azure.com";
        options.Validate(null).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("CareBridge <carebridge@example.com>")]
    public void Options_WithASenderThatIsNotPlain_AreRefused(string sender) =>
        new EmailOptions { SenderAddress = sender }.Validate("Endpoint=smtp://localhost:1025").ShouldHaveSingleItem().ShouldContain("SenderAddress");

    [Fact]
    public void Options_WithAnUnknownProvider_AreRefused() =>
        new EmailOptions { Provider = (EmailProvider)42 }.Validate("Endpoint=smtp://localhost:1025").ShouldHaveSingleItem().ShouldContain("Smtp or AzureCommunicationServices");

    [Fact]
    public async Task AzureCommunicationEmailSender_SendsPlainText_FromTheSender_WithTheNotificationHeader()
    {
        var client = new RecordingEmailClient();
        var options = Options.Create(new EmailOptions
        {
            Provider = EmailProvider.AzureCommunicationServices,
            SenderAddress = "DoNotReply@carebridge.example.com",
        });
        var sender = new AzureCommunicationEmailSender(options, client);
        var notificationId = Guid.CreateVersion7();

        await sender.SendAsync(new EmailMessage("cora@example.com", "[CareBridge] Critical alert", "Body", notificationId), TestContext.Current.CancellationToken);

        client.WaitUntil.ShouldBe(WaitUntil.Started, "the call returns when the service accepted the message, like SMTP");
        var sent = client.Message.ShouldNotBeNull();
        sent.SenderAddress.ShouldBe("DoNotReply@carebridge.example.com");
        sent.Recipients.To.ShouldHaveSingleItem().Address.ShouldBe("cora@example.com");
        sent.Content.Subject.ShouldBe("[CareBridge] Critical alert");
        sent.Content.PlainText.ShouldBe("Body");
        sent.Content.Html.ShouldBeNull();
        sent.Headers[SmtpEmailSender.NotificationIdHeader].ShouldBe(notificationId.ToString());
    }

    [Fact]
    public void Host_BindsTheDefaultRouting_AndUsesSmtp()
    {
        using var client = factory.CreateClient(); // starts the host

        var policy = factory.Services.GetRequiredService<RoutingPolicy>();
        policy.Rules.Count.ShouldBe(4);
        var missed = policy.Rules.Where(rule => rule.Kind == NotificationKind.AppointmentMissed).ShouldHaveSingleItem();
        missed.Roles.ShouldBe(["CareCoordinator"], ignoreOrder: true);
        missed.Channels.ShouldBe([NotificationChannel.InApp], ignoreOrder: true);
        missed.Severities.ShouldBeEmpty();
        policy.Recipients.Select(recipient => recipient.UserKey).ShouldBe(
            ["synthetic-persona-cora", "synthetic-persona-dr-lee", "synthetic-persona-omar", "synthetic-persona-ava"]);
        policy.Recipients.Select(recipient => recipient.EmailAddress).ShouldAllBe(address => address!.EndsWith("@example.com", StringComparison.Ordinal));
        factory.Services.GetRequiredService<IEmailSender>().ShouldBeOfType<SmtpEmailSender>();
        factory.Services.GetRequiredService<EmailRetrySchedule>().Delays.ShouldBe(
            [TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)]);
        factory.Services.GetRequiredService<IOptions<NotificationLinkOptions>>().Value.SpaBaseUrl.ShouldBe(new Uri("https://localhost:7100"));
    }

    [Fact]
    public void RoutingOptions_WithAnUnknownRole_DoNotBuildAPolicy()
    {
        var options = new NotificationRoutingOptions();
        var rule = new RoutingRuleOptions { Kind = NotificationKind.AlertRaised };
        rule.Severities.Add(Severity.Critical);
        rule.Roles.Add("Pharmacist");
        rule.Channels.Add(NotificationChannel.Email);
        options.Rules.Add(rule);
        var recipient = new RecipientOptions { UserKey = "synthetic-persona-cora", EmailAddress = " " };
        recipient.Roles.Add("CareCoordinator");
        options.Recipients.Add(recipient);

        options.ToPolicy().Error.ShouldBeOfType<Domain.Common.DomainError.ValidationFailed>().Problem.ShouldContain("Pharmacist");
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("ftp://carebridge.example.com", false)]
    [InlineData("https://carebridge.example.com", true)]
    [InlineData("http://localhost:5173", true)]
    public void LinkOptions_NeedAnAbsoluteHttpUrl(string? url, bool valid) =>
        new NotificationLinkOptions { SpaBaseUrl = url is null ? null : new Uri(url) }.IsValid().ShouldBe(valid);

    /// <summary>An <see cref="EmailClient"/> that records the message instead of calling the service.</summary>
    private sealed class RecordingEmailClient : EmailClient
    {
        public WaitUntil? WaitUntil { get; private set; }

        public AcsEmailMessage? Message { get; private set; }

        public override Task<EmailSendOperation> SendAsync(WaitUntil wait, AcsEmailMessage message, CancellationToken cancellationToken = default)
        {
            WaitUntil = wait;
            Message = message;
            return Task.FromResult<EmailSendOperation>(null!);
        }
    }
}
