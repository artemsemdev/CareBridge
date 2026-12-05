using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CareBridge.Bff.Configuration;

/// <summary>
/// Validates <see cref="BffOptions.DemoSignIn"/> at start-up (#100). The demo sign-in fills in Keycloak's login form, so
/// it is refused with any other identity provider, and it is a local-demo convenience, so it is refused outside the
/// Development environment, which only the AppHost's run mode sets: a deployed BFF never starts with it. Each persona
/// needs a user name and a password.
/// </summary>
/// <param name="environment">The host environment.</param>
internal sealed partial class BffDemoSignInValidator(IHostEnvironment environment) : IValidateOptions<BffOptions>
{
    public ValidateOptionsResult Validate(string? name, BffOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var demo = options.DemoSignIn;
        if (!demo.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();
        if (!environment.IsDevelopment())
        {
            failures.Add("Bff:DemoSignIn:Enabled is allowed only in the Development environment (the AppHost's run mode).");
        }

        if (options.IdentityProvider != BffIdentityProvider.Keycloak)
        {
            failures.Add("Bff:DemoSignIn:Enabled works only with Bff:IdentityProvider=Keycloak, whose login form it fills in.");
        }

        if (demo.Personas.Count == 0)
        {
            failures.Add("Bff:DemoSignIn:Personas must name at least one persona when the demo sign-in is enabled.");
        }

        foreach (var (key, persona) in demo.Personas)
        {
            if (!PersonaKey().IsMatch(key))
            {
                failures.Add($"Bff:DemoSignIn:Personas:{key}: a persona key is lower-case kebab case, for example dr-lee.");
            }

            if (string.IsNullOrWhiteSpace(persona.UserName) || string.IsNullOrEmpty(persona.Password))
            {
                failures.Add($"Bff:DemoSignIn:Personas:{key} needs a UserName and a Password (from the persona's secret parameter).");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$")]
    private static partial Regex PersonaKey();
}
