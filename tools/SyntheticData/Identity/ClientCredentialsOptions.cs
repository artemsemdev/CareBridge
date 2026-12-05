using Microsoft.Extensions.Options;

namespace CareBridge.SyntheticData.Identity;

/// <summary>
/// The generator's own identity (ADR-018 §3, #99), section <see cref="SectionName"/>: a confidential client that gets its
/// tokens with the client credentials grant, one per context API (<see cref="SyntheticDataOptions"/> names each API's
/// scope). The AppHost sets every value (<c>WithCareBridgeClientCredentials</c> in CareBridge.Hosting); the secret is a
/// generated Aspire parameter locally and a Key Vault reference in Azure, never in a tracked file.
/// </summary>
internal sealed class ClientCredentialsOptions
{
    /// <summary>The configuration section: <c>CareBridge:ClientCredentials</c>.</summary>
    public const string SectionName = "CareBridge:ClientCredentials";

    /// <summary>
    /// Gets or sets the OIDC authority, for example <c>http://localhost:8080/realms/carebridge</c>. The token endpoint
    /// comes from its discovery document.
    /// </summary>
    public string? Authority { get; set; }

    /// <summary>Gets or sets the client ID: <c>carebridge-synthetic-data</c> in the local realm.</summary>
    public string? ClientId { get; set; }

    /// <summary>Gets or sets the client secret.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the authority may be plain HTTP. Always allowed in Development; the AppHost
    /// sets it for the local Keycloak container.
    /// </summary>
    public bool AllowHttpMetadata { get; set; }
}

/// <summary>Refuses an identity the generator could not get a token with, at start-up (<c>ValidateOnStart</c>).</summary>
/// <param name="environment">The host environment.</param>
internal sealed class ClientCredentialsOptionsValidator(IHostEnvironment environment) : IValidateOptions<ClientCredentialsOptions>
{
    private const string Hint = "The AppHost sets it through WithCareBridgeClientCredentials (CareBridge.Hosting); see tools/SyntheticData/README.md.";

    public ValidateOptionsResult Validate(string? name, ClientCredentialsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        const string section = ClientCredentialsOptions.SectionName;
        var failures = new List<string>();
        if (!Uri.TryCreate(options.Authority, UriKind.Absolute, out var authority)
            || (authority.Scheme != Uri.UriSchemeHttps && authority.Scheme != Uri.UriSchemeHttp))
        {
            failures.Add($"{section}:Authority must be the absolute http(s) URL of the identity provider. {Hint}");
        }
        else if (authority.Scheme == Uri.UriSchemeHttp && !(environment.IsDevelopment() || options.AllowHttpMetadata))
        {
            failures.Add($"{section}:Authority must use HTTPS outside Development. Set {section}:AllowHttpMetadata only for a local identity provider.");
        }

        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            failures.Add($"{section}:ClientId is not configured. {Hint}");
        }

        if (string.IsNullOrWhiteSpace(options.ClientSecret))
        {
            failures.Add($"{section}:ClientSecret is not configured. {Hint}");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
