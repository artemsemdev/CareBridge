using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CareBridge.BuildingBlocks.Security.Authentication;

/// <summary>
/// Refuses a trust configuration that would make the service accept the wrong tokens, or none: a missing authority,
/// audience or authorized party, a relative authority or issuer, an HTTP authority or issuer outside Development, or a
/// machine client that is empty or the BFF itself. Runs at start-up (<c>ValidateOnStart</c>), so the service fails to
/// start instead of failing open (ADR-018 §3).
/// </summary>
internal sealed class CareBridgeSecurityOptionsValidator(IHostEnvironment environment) : IValidateOptions<CareBridgeSecurityOptions>
{
    private const string Hint = "The AppHost sets it through WithCareBridgeIdentity (CareBridge.Hosting); see docs/developer/security.md.";

    public ValidateOptionsResult Validate(string? name, CareBridgeSecurityOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        var section = CareBridgeSecurityOptions.SectionName;

        if (string.IsNullOrWhiteSpace(options.Authority))
        {
            failures.Add($"{section}:Authority is not configured: the service cannot validate tokens without its identity provider. {Hint}");
        }
        else if (!Uri.TryCreate(options.Authority, UriKind.Absolute, out var authority)
            || (authority.Scheme != Uri.UriSchemeHttps && authority.Scheme != Uri.UriSchemeHttp))
        {
            failures.Add($"{section}:Authority must be an absolute http(s) URL, for example https://login.example.com/realms/carebridge.");
        }
        else if (authority.Scheme == Uri.UriSchemeHttp && !AllowsHttp(options))
        {
            failures.Add(
                $"{section}:Authority must use HTTPS outside the Development environment. Set {section}:AllowHttpMetadata "
                + "to true only for a local identity provider.");
        }

        if (options.Issuer is not null)
        {
            if (!Uri.TryCreate(options.Issuer, UriKind.Absolute, out var issuer)
                || (issuer.Scheme != Uri.UriSchemeHttps && issuer.Scheme != Uri.UriSchemeHttp))
            {
                failures.Add(
                    $"{section}:Issuer must be an absolute http(s) URL, for example https://{{tenant ID}}.ciamlogin.com/{{tenant ID}}/v2.0, "
                    + "or not set at all, to take the issuer from the authority's discovery document.");
            }
            else if (issuer.Scheme == Uri.UriSchemeHttp && !AllowsHttp(options))
            {
                failures.Add($"{section}:Issuer must use HTTPS outside the Development environment.");
            }
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            failures.Add($"{section}:Audience is not configured: set it to the context audience, for example carebridge-care-management (in Entra External ID, the API app's client ID). {Hint}");
        }

        if (string.IsNullOrWhiteSpace(options.AuthorizedParty))
        {
            failures.Add($"{section}:AuthorizedParty is not configured: set it to the BFF's client ID, carebridge-bff (in Entra External ID, the BFF app's client ID). {Hint}");
        }

        foreach (var client in options.MachineClients)
        {
            if (string.IsNullOrWhiteSpace(client))
            {
                failures.Add($"{section}:MachineClients has an empty entry. List the client IDs of the machine clients the service trusts, or none.");
            }
            else if (string.Equals(client, options.AuthorizedParty, StringComparison.Ordinal))
            {
                failures.Add($"{section}:MachineClients must not contain the authorized party '{client}': the BFF calls with user tokens only.");
            }
        }

        if (options.ClockSkew < TimeSpan.Zero || options.ClockSkew > TimeSpan.FromMinutes(5))
        {
            failures.Add($"{section}:ClockSkew must be between 0 and 5 minutes.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    internal bool AllowsHttp(CareBridgeSecurityOptions options) => environment.IsDevelopment() || options.AllowHttpMetadata;
}
