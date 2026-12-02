using System.Security.Cryptography;

namespace CareBridge.BuildingBlocks.Testing.Containers;

/// <summary>
/// Creates throwaway passwords for test containers. A new value is generated for every fixture instance, used
/// only inside the test process and never written to a file, so no credential is ever committed (CLAUDE.md,
/// test strategy §8).
/// </summary>
public static class GeneratedSecret
{
    /// <summary>
    /// Creates a password that meets SQL Server's complexity rules (upper and lower case, digit and symbol) and is
    /// safe in connection strings.
    /// </summary>
    /// <param name="prefix">A short readable prefix that starts with an upper-case letter, for example <c>Pg</c>.</param>
    /// <returns>A random password such as <c>Pg1!3f2a9c...</c>.</returns>
    public static string Create(string prefix) =>
        $"{prefix}1!{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}";
}
