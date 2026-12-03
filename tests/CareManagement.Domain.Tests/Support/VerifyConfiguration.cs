using System.Runtime.CompilerServices;

namespace CareManagement.Domain.Tests.Support;

internal static class VerifyConfiguration
{
    /// <summary>Writes snapshots as UTF-8 without a byte order mark, like the template files themselves.</summary>
    [ModuleInitializer]
    internal static void Initialize() => VerifierSettings.UseUtf8NoBom();
}
