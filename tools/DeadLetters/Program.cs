using CareBridge.BuildingBlocks.Data.Entra;
using CareBridge.BuildingBlocks.Messaging.DeadLetters;
using Microsoft.Extensions.Configuration;

namespace CareBridge.DeadLetters;

/// <summary>
/// carebridge-dead-letters (#92): lists, replays and purges a context's dead letters. Usage: <c>carebridge-dead-letters --help</c>.
/// </summary>
/// <remarks>
/// In Azure the connection string has no password; the tool then signs in to PostgreSQL with Microsoft Entra ID as the
/// operator (<c>az login</c>), like any CareBridge host run outside Azure (<see cref="CareBridgeAzureCredential"/>).
/// </remarks>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        var tool = new DeadLetterTool(
            Console.Out,
            Console.Error,
            Environment.GetEnvironmentVariable,
            (connectionString, schema) => DeadLetterAdmin.Open(connectionString, () => CareBridgeAzureCredential.Create(configuration), schema));

        return await tool.RunAsync(args, cancellation.Token).ConfigureAwait(false);
    }
}
