using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace CareBridge.Bff.Configuration;

/// <summary>
/// Validates <see cref="BffOptions"/> at start-up (<c>ValidateOnStart</c>), so a BFF without an authority or client
/// credentials, or with a route table that cannot work, never starts (ADR-018 §3).
/// </summary>
internal sealed partial class BffOptionsValidator : IValidateOptions<BffOptions>
{
    public ValidateOptionsResult Validate(string? name, BffOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (!Uri.TryCreate(options.Authority, UriKind.Absolute, out var authority)
            || authority.Scheme is not ("https" or "http"))
        {
            failures.Add("Bff:Authority must be the absolute URL of the OIDC issuer, for example https://login.example.com/realms/carebridge.");
        }
        else if (authority.Scheme == "http" && options.RequireHttpsMetadata)
        {
            failures.Add("Bff:Authority uses http, which is allowed only with Bff:RequireHttpsMetadata=false (the local Keycloak container).");
        }

        if (string.IsNullOrWhiteSpace(options.ClientId))
        {
            failures.Add("Bff:ClientId is required.");
        }

        if (string.IsNullOrWhiteSpace(options.ClientSecret))
        {
            failures.Add("Bff:ClientSecret is required. Set it from a secret parameter or Key Vault, never in a tracked file.");
        }

        if (!Enum.IsDefined(options.IdentityProvider))
        {
            failures.Add("Bff:IdentityProvider must be Keycloak or EntraExternalId.");
        }

        if (options.ApiScopeTemplate is not null && !options.ApiScopeTemplate.Contains(BffOptions.AudiencePlaceholder, StringComparison.Ordinal))
        {
            failures.Add($"Bff:ApiScopeTemplate must contain {BffOptions.AudiencePlaceholder}, for example api://<tenant ID>/{BffOptions.AudiencePlaceholder}/access_as_user.");
        }
        else if (options.IdentityProvider == BffIdentityProvider.EntraExternalId && options.ApiScopeTemplate is null)
        {
            failures.Add("Bff:ApiScopeTemplate is required with Bff:IdentityProvider=EntraExternalId: the API scope that infra/entra "
                + $"creates, api://<tenant ID>/{BffOptions.AudiencePlaceholder}/access_as_user.");
        }

        if (options.DataProtection.KeyVaultKeyUri is { } keyUri && (!keyUri.IsAbsoluteUri || keyUri.Scheme != Uri.UriSchemeHttps))
        {
            failures.Add("Bff:DataProtection:KeyVaultKeyUri must be the absolute https identifier of a Key Vault key.");
        }

        if (options.SessionIdleTimeout <= TimeSpan.Zero || options.SessionAbsoluteLifetime < options.SessionIdleTimeout)
        {
            failures.Add("Bff:SessionIdleTimeout must be positive and no longer than Bff:SessionAbsoluteLifetime.");
        }

        if (options.TokenRefreshThreshold < TimeSpan.Zero)
        {
            failures.Add("Bff:TokenRefreshThreshold must not be negative.");
        }

        if (options.MaxRequestBodySize <= 0)
        {
            failures.Add("Bff:MaxRequestBodySize must be positive.");
        }

        if (options.RateLimiting.PermitLimit <= 0 || options.RateLimiting.Window <= TimeSpan.Zero)
        {
            failures.Add("Bff:RateLimiting:PermitLimit and Bff:RateLimiting:Window must be positive.");
        }

        if (options.AccessAudit.Window < TimeSpan.Zero || options.AccessAudit.Window > BffAccessAuditOptions.MaxWindow)
        {
            failures.Add($"Bff:AccessAudit:Window must be between zero and {BffAccessAuditOptions.MaxWindow:c}.");
        }

        if (options.AccessAudit.QueueCapacity <= 0)
        {
            failures.Add("Bff:AccessAudit:QueueCapacity must be positive.");
        }

        var resilience = options.Resilience;
        if (resilience.Timeout <= TimeSpan.Zero)
        {
            failures.Add("Bff:Resilience:Timeout must be positive.");
        }

        // Polly's own limits for the circuit breaker: a ratio in (0, 1], at least 2 calls, a window and a break of at
        // least 0.5 s.
        if (resilience.FailureRatio is <= 0 or > 1 || resilience.MinimumThroughput < 2
            || resilience.SamplingDuration < TimeSpan.FromMilliseconds(500) || resilience.BreakDuration < TimeSpan.FromMilliseconds(500))
        {
            failures.Add("Bff:Resilience: FailureRatio must be in (0, 1], MinimumThroughput at least 2, and SamplingDuration and "
                + "BreakDuration at least 0.5 seconds.");
        }

        foreach (var (context, route) in options.Contexts)
        {
            if (!ContextName().IsMatch(context))
            {
                failures.Add($"Bff:Contexts:{context}: a context name is lower-case kebab case, for example care-management.");
            }

            if (route.Address is not null && !Uri.TryCreate(route.Address, UriKind.Absolute, out _))
            {
                failures.Add($"Bff:Contexts:{context}:Address must be an absolute URL.");
            }
        }

        AddAddressFailure(failures, "Bff:Spa:DevServerAddress", options.Spa.DevServerAddress);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void AddAddressFailure(List<string> failures, string key, string? address)
    {
        if (address is not null && !Uri.TryCreate(address, UriKind.Absolute, out _))
        {
            failures.Add($"{key} must be an absolute URL.");
        }
    }

    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$")]
    private static partial Regex ContextName();
}
