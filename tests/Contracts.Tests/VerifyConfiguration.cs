using System.Runtime.CompilerServices;

namespace Contracts.Tests;

internal static class VerifyConfiguration
{
    /// <summary>
    /// Writes snapshots as UTF-8 without a byte order mark, the same encoding as
    /// <c>contracts/events/*.schema.json</c>.
    /// </summary>
    [ModuleInitializer]
    internal static void Initialize() => VerifierSettings.UseUtf8NoBom();
}
