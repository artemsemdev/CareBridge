using System.Data.Common;
using System.Net.Mail;

namespace Notifications.Api.Infrastructure.Email;

/// <summary>The e-mail provider: the configuration switch between local SMTP and Azure Communication Services.</summary>
public enum EmailProvider
{
    /// <summary>SMTP, to Mailpit in run mode: the server from <c>ConnectionStrings:mailpit</c>.</summary>
    Smtp,

    /// <summary>Azure Communication Services Email, signed in with the app's managed identity: the endpoint from configuration.</summary>
    AzureCommunicationServices,
}

/// <summary>
/// The e-mail settings, bound from <c>Notifications:Email</c> and checked at start-up. The defaults are in
/// <c>appsettings.json</c> as well, so the configuration shows them. No setting is a secret: SMTP to Mailpit needs no
/// credentials, and Azure Communication Services is reached with the managed identity, never a connection string or key.
/// </summary>
public sealed class EmailOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Notifications:Email";

    /// <summary>The connection name of the SMTP server: the Mailpit resource of the AppHost.</summary>
    public const string SmtpConnectionName = "mailpit";

    /// <summary>Gets or sets the provider. <see cref="EmailProvider.Smtp"/> by default; the AppHost's Azure publish sets the other.</summary>
    public EmailProvider Provider { get; set; } = EmailProvider.Smtp;

    /// <summary>Gets or sets the sender's address (synthetic locally; the Azure managed domain's <c>DoNotReply@...</c> in Azure).</summary>
    public string SenderAddress { get; set; } = "carebridge-notifications@example.com";

    /// <summary>
    /// Gets or sets the delay before each retry of a failed e-mail, in order: at most 10, each from 1 second to 1 day.
    /// <c>appsettings.json</c> sets 10 seconds, 1, 5 and 15 minutes, so an e-mail is attempted up to five times.
    /// </summary>
    public IList<TimeSpan> RetryDelays { get; } = [];

    /// <summary>Gets or sets the Azure Communication Services settings, used with <see cref="EmailProvider.AzureCommunicationServices"/>.</summary>
    public AzureCommunicationServicesOptions AzureCommunicationServices { get; set; } = new();

    /// <summary>Checks the settings against the configuration's connection strings.</summary>
    /// <param name="smtpConnectionString">The value of <c>ConnectionStrings:mailpit</c>, or <see langword="null"/>.</param>
    /// <returns>The problems; empty when the settings are valid.</returns>
    public IReadOnlyList<string> Validate(string? smtpConnectionString)
    {
        var problems = new List<string>();
        if (!MailAddress.TryCreate(SenderAddress, out var sender) || sender.Address != SenderAddress)
        {
            problems.Add("Notifications:Email:SenderAddress must be a plain e-mail address.");
        }

        switch (Provider)
        {
            case EmailProvider.Smtp when SmtpEndpoint.TryParse(smtpConnectionString) is null:
                problems.Add($"Notifications:Email:Provider is Smtp, but ConnectionStrings:{SmtpConnectionName} is not 'Endpoint=smtp://host:port'.");
                break;
            case EmailProvider.AzureCommunicationServices when !Uri.TryCreate(AzureCommunicationServices.Endpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme != Uri.UriSchemeHttps:
                problems.Add("Notifications:Email:Provider is AzureCommunicationServices, but Notifications:Email:AzureCommunicationServices:Endpoint is not an https URL.");
                break;
            case EmailProvider.Smtp or EmailProvider.AzureCommunicationServices:
                break;
            default:
                problems.Add("Notifications:Email:Provider must be Smtp or AzureCommunicationServices.");
                break;
        }

        return problems;
    }
}

/// <summary>The Azure Communication Services settings.</summary>
public sealed class AzureCommunicationServicesOptions
{
    /// <summary>
    /// Gets or sets the resource's endpoint, for example <c>https://cb-dev-acs.unitedstates.communication.azure.com</c>.
    /// The app signs in with its managed identity, which has a role on the resource (infra/azure).
    /// </summary>
    public string? Endpoint { get; set; }
}

/// <summary>The SMTP server of a connection string <c>Endpoint=smtp://host:port</c>, as the Mailpit resource writes it.</summary>
/// <param name="Host">The host.</param>
/// <param name="Port">The port.</param>
/// <param name="UseTls">Whether to use TLS from the start (<c>smtps://</c>).</param>
public sealed record SmtpEndpoint(string Host, int Port, bool UseTls)
{
    /// <summary>Parses a connection string; <see langword="null"/> when it is missing or not an SMTP endpoint.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <returns>The endpoint, or <see langword="null"/>.</returns>
    public static SmtpEndpoint? TryParse(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        var builder = new DbConnectionStringBuilder();
        try
        {
            builder.ConnectionString = connectionString;
        }
        catch (ArgumentException)
        {
            return null;
        }

        if (!builder.TryGetValue("Endpoint", out var value)
            || !Uri.TryCreate(value as string, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("smtp" or "smtps")
            || string.IsNullOrEmpty(uri.Host))
        {
            return null;
        }

        var useTls = uri.Scheme == "smtps";
        var port = uri.Port > 0 ? uri.Port : useTls ? 465 : 25;
        return new SmtpEndpoint(uri.Host, port, useTls);
    }
}
