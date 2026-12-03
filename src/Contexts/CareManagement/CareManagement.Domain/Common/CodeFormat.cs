using System.Text.RegularExpressions;

namespace CareManagement.Domain.Common;

/// <summary>
/// The format of the codes the context defines itself, such as template and milestone codes: lower-case kebab-case
/// starting with a letter, at most <see cref="MaxLength"/> characters, for example <c>heart-failure</c> or
/// <c>follow-up-call-48h</c>. Codes may appear in events, so the format leaves no room for free text.
/// </summary>
internal static partial class CodeFormat
{
    /// <summary>The maximum length of a code.</summary>
    public const int MaxLength = 64;

    /// <summary>Checks a code.</summary>
    /// <param name="value">The code, already trimmed.</param>
    /// <returns><see langword="true"/> when it has the code format.</returns>
    public static bool IsValid(string value) => value.Length <= MaxLength && Format().IsMatch(value);

    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex Format();
}
