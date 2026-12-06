using System.Runtime.CompilerServices;

namespace CareManagement.Api.Tests.Infrastructure;

internal static class VerifyConfiguration
{
    /// <summary>Writes snapshots as UTF-8 without a byte order mark, like the other committed JSON files.</summary>
    [ModuleInitializer]
    internal static void Initialize() => VerifierSettings.UseUtf8NoBom();
}
