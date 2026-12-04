using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Insights.Api.Features.Shared;

/// <summary>A validated day range of a chart, both days included, in UTC days.</summary>
/// <param name="From">The first day.</param>
/// <param name="To">The last day.</param>
internal sealed record DayRange(DateOnly From, DateOnly To);

/// <summary>
/// The query parameters the insights endpoints share, validated as the API conventions require: a value that is not valid
/// is a <c>400</c> validation problem on that parameter.
/// </summary>
internal static class QueryParameters
{
    /// <summary>The days a chart shows when the client names no range: the last 30, today included.</summary>
    public const int DefaultRangeDays = 30;

    /// <summary>The longest range a chart may ask for: a year, leap day included.</summary>
    public const int MaxRangeDays = 366;

    /// <summary>A <c>400</c> validation problem.</summary>
    /// <param name="errors">The problems by parameter, in camelCase.</param>
    /// <returns>The problem result.</returns>
    public static ProblemHttpResult Validation(IDictionary<string, string[]> errors) =>
        TypedResults.Problem(new HttpValidationProblemDetails(errors) { Status = StatusCodes.Status400BadRequest });

    /// <summary>
    /// Resolves a chart's range: <c>to</c> defaults to today (UTC) and <c>from</c> to the 30 days that end on <c>to</c>.
    /// </summary>
    /// <param name="from">The <c>from</c> value.</param>
    /// <param name="to">The <c>to</c> value.</param>
    /// <param name="now">The current time.</param>
    /// <param name="errors">Collects the problems.</param>
    /// <returns>The range, or <see langword="null"/> when it is not valid.</returns>
    public static DayRange? Range(DateOnly? from, DateOnly? to, DateTimeOffset now, Dictionary<string, string[]> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        var last = to ?? DateOnly.FromDateTime(now.UtcDateTime);
        var first = from ?? last.AddDays(-(DefaultRangeDays - 1));
        if (first > last)
        {
            errors["from"] = ["The from day must not be after the to day."];
            return null;
        }

        if (last.DayNumber - first.DayNumber + 1 > MaxRangeDays)
        {
            errors["to"] = [$"The range must not be longer than {MaxRangeDays} days."];
            return null;
        }

        return new DayRange(first, last);
    }

    /// <summary>
    /// Parses the camelCase names of an enum, exactly as the API writes them; a number or another spelling is an error on
    /// the parameter.
    /// </summary>
    /// <typeparam name="TEnum">The enum.</typeparam>
    /// <param name="values">The repeated parameter's values.</param>
    /// <param name="parameter">The parameter.</param>
    /// <param name="errors">Collects the problems.</param>
    /// <returns>The distinct members, in the order given.</returns>
    public static List<TEnum> Members<TEnum>(string[]? values, string parameter, Dictionary<string, string[]> errors)
        where TEnum : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(errors);

        var names = Enum.GetValues<TEnum>().ToDictionary(value => JsonNamingPolicy.CamelCase.ConvertName(value.ToString()), StringComparer.Ordinal);
        var parsed = new List<TEnum>();
        foreach (var value in values ?? [])
        {
            if (value is not null && names.TryGetValue(value, out var member))
            {
                if (!parsed.Contains(member))
                {
                    parsed.Add(member);
                }
            }
            else
            {
                errors[parameter] = [$"The {parameter} must be one of: {string.Join(", ", names.Keys)}."];
            }
        }

        return parsed;
    }
}
