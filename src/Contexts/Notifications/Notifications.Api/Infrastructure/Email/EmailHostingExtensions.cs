using CareBridge.BuildingBlocks.Data.Entra;
using Microsoft.Extensions.Options;
using Notifications.Domain.Common;
using Notifications.Domain.Delivery;

namespace Notifications.Api.Infrastructure.Email;

/// <summary>Registers the e-mail channel: its settings, checked at start-up, and the sender of the configured provider.</summary>
internal static class EmailHostingExtensions
{
    /// <summary>
    /// Binds <see cref="EmailOptions"/> and registers the <see cref="IEmailSender"/> of <see cref="EmailOptions.Provider"/>:
    /// <see cref="SmtpEmailSender"/> for <c>Smtp</c> (Mailpit locally), <see cref="AzureCommunicationEmailSender"/> for
    /// <c>AzureCommunicationServices</c> (Azure), and the <see cref="EmailRetrySchedule"/>. A provider without its settings,
    /// or an invalid schedule, stops the host at start-up with every problem listed.
    /// </summary>
    /// <param name="builder">The host builder.</param>
    /// <returns>The same builder.</returns>
    public static IHostApplicationBuilder AddEmail(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddOptions<EmailOptions>()
            .BindConfiguration(EmailOptions.SectionName)
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<EmailOptions>, EmailOptionsValidator>();

        // The provider is read when the host is built, so a deployment switches it with one setting
        // (Notifications__Email__Provider) and the other sender is never constructed.
        var provider = builder.Configuration.GetValue($"{EmailOptions.SectionName}:{nameof(EmailOptions.Provider)}", EmailProvider.Smtp);
        if (provider == EmailProvider.AzureCommunicationServices)
        {
            builder.Services.TryAddCareBridgeAzureCredential();
            builder.Services.AddSingleton<IEmailSender, AzureCommunicationEmailSender>();
        }
        else
        {
            builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
        }

        builder.Services.AddSingleton(services => EmailRetrySchedule.Create(services.GetRequiredService<IOptions<EmailOptions>>().Value.RetryDelays) switch
        {
            EmailRetrySchedule schedule => schedule,
            DomainError error => throw new OptionsValidationException(EmailOptions.SectionName, typeof(EmailOptions), [error.ToString()]),
        });

        return builder;
    }

    /// <summary>Checks <see cref="EmailOptions"/> and its retry schedule, and lists every problem.</summary>
    /// <param name="configuration">The configuration, for the SMTP connection string.</param>
    private sealed class EmailOptionsValidator(IConfiguration configuration) : IValidateOptions<EmailOptions>
    {
        public ValidateOptionsResult Validate(string? name, EmailOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            var problems = options.Validate(configuration.GetConnectionString(EmailOptions.SmtpConnectionName)).ToList();
            if (EmailRetrySchedule.Create(options.RetryDelays).Error is DomainError.ValidationFailed retry)
            {
                problems.Add($"Notifications:Email:RetryDelays: {retry.Problem}");
            }

            return problems.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
        }
    }
}
