using System.Text.Json;
using Aspire.Hosting.Azure;
using Aspire.Hosting.Dotnet;

namespace CareBridge.AppHost;

/// <summary>
/// The e-mail channel of the Notifications context (#80): Mailpit with <c>aspire run</c>, Azure Communication Services
/// Email when the AppHost is published. The API switches with one setting, <c>Notifications__Email__Provider</c>.
/// </summary>
internal static class NotificationsEmailExtensions
{
    /// <summary>The resource name of the module with the Communication Services resources (azure/notifications-email.bicep).</summary>
    public const string EmailResourceName = "notifications-email";

    /// <summary>
    /// Gives the notifications API its e-mail channel and the base URL of the links in its messages.
    /// <list type="bullet">
    /// <item><description>
    /// Run mode: SMTP to Mailpit (<c>ConnectionStrings__mailpit</c>, the API waits for it), and the BFF's URL, which
    /// serves the SPA, as the link base.
    /// </description></item>
    /// <item><description>
    /// Publish mode: Azure Communication Services Email with an Azure-managed sender domain
    /// (azure/notifications-email.bicep). The API signs in with its own user-assigned managed identity, which the
    /// module grants Communication and Email Service Owner on the Communication Services resource: no connection string,
    /// no access key. The links point to the BFF's container app.
    /// </description></item>
    /// </list>
    /// </summary>
    /// <param name="api">The notifications API (AddCareBridgeContext).</param>
    /// <param name="mailpit">The local Mailpit, used in run mode only (it is excluded from Azure).</param>
    /// <param name="bff">The BFF, whose URL is the base of the links in a notification.</param>
    /// <param name="bffUrl">The BFF's URL in run mode (AppHost:BffUrl).</param>
    /// <returns>The API.</returns>
    public static IResourceBuilder<DotnetProjectResource> WithNotificationsEmail(
        this IResourceBuilder<DotnetProjectResource> api,
        IResourceBuilder<MailPitContainerResource> mailpit,
        IResourceBuilder<DotnetProjectResource> bff,
        Uri bffUrl)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(mailpit);
        ArgumentNullException.ThrowIfNull(bff);
        ArgumentNullException.ThrowIfNull(bffUrl);

        var builder = api.ApplicationBuilder;
        if (!builder.ExecutionContext.IsPublishMode)
        {
            return api
                .WithReference(mailpit)
                .WaitFor(mailpit)
                .WithEnvironment("Notifications__Email__Provider", "Smtp")
                .WithEnvironment("Notifications__Links__SpaBaseUrl", bffUrl.GetLeftPart(UriPartial.Authority));
        }

        var options = AzureLandingZoneOptions.From(builder.Configuration, builder.Environment.EnvironmentName);

        // The API's identity, declared here rather than left to Aspire, so the module below can grant it the e-mail role.
        // Aspire uses it for the API's other role assignments (PostgreSQL, Service Bus) as well; its name and module are
        // the ones Aspire would generate ("notifications-identity", cb-<env>-id-notifications).
        var identity = builder.AddAzureUserAssignedIdentity($"{api.Resource.Name}-identity");
        var email = builder.AddBicepTemplate(EmailResourceName, "azure/notifications-email.bicep")
            .WithParameter("namePrefix", $"{AzureLandingZoneOptions.NamePrefix}-{options.Environment}")
            .WithParameter("principalId", identity.GetOutput("principalId"))
            // The environment's tags (app, env, owner, cost-center), as JSON: a template parameter takes strings only.
            .WithParameter("tagsJson", JsonSerializer.Serialize(options.Tags));

        return api
            .WithAzureUserAssignedIdentity(identity)
            .WithEnvironment("Notifications__Email__Provider", "AzureCommunicationServices")
            .WithEnvironment("Notifications__Email__AzureCommunicationServices__Endpoint", email.GetOutput("endpoint"))
            .WithEnvironment("Notifications__Email__SenderAddress", email.GetOutput("senderAddress"))
            .WithEnvironment("Notifications__Links__SpaBaseUrl", bff.GetEndpoint("http"));
    }
}
