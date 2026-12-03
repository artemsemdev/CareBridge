using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using CareManagement.Domain.Cases;

namespace CareManagement.Api.Features.ListCases;

/// <summary>The column the case list sorts by.</summary>
internal enum CaseSortKey
{
    /// <summary>The discharge date.</summary>
    DischargeDate,

    /// <summary>When the case was opened.</summary>
    OpenedAt,

    /// <summary>The status, in <see cref="CaseListSort.StatusOrder"/>.</summary>
    Status,
}

/// <summary>
/// One order of the case list: the value of the <c>sort</c> parameter (API conventions section 7, "Sorting"). The value
/// is a field name, ascending, or the field name with a leading <c>-</c>, descending. The id breaks ties in the same
/// direction, so every order is total and pages never overlap or skip.
/// </summary>
/// <param name="Value">The parameter value, for example <c>-dischargeDate</c>.</param>
/// <param name="Key">The column.</param>
/// <param name="Descending">Whether the order is descending.</param>
internal sealed record CaseListSort(string Value, CaseSortKey Key, bool Descending)
{
    /// <summary>The order without a <c>sort</c> parameter: newest discharge first.</summary>
    public static readonly CaseListSort Default = new("-dischargeDate", CaseSortKey.DischargeDate, Descending: true);

    /// <summary>
    /// The case statuses in lifecycle order, which <c>sort=status</c> follows (not the alphabetical order of their
    /// names): the states a case passes through while it is followed up, in that order, then the two terminal states,
    /// Readmitted (an adverse end, reviewed first) before Closed. The SPA's status filter shows them in the same order.
    /// The database computes the rank in the generated column <c>cases.status_rank</c> from this list
    /// (<see cref="StatusRankSql"/>): changing the order is a migration.
    /// </summary>
    public static readonly IReadOnlyList<CaseStatus> StatusOrder =
        [CaseStatus.Open, CaseStatus.Active, CaseStatus.OnHold, CaseStatus.Readmitted, CaseStatus.Closed];

    /// <summary>Every accepted value of the <c>sort</c> parameter, the default first, as the OpenAPI enum lists them.</summary>
    public static readonly IReadOnlyList<CaseListSort> All =
    [
        Default,
        new("dischargeDate", CaseSortKey.DischargeDate, Descending: false),
        new("-openedAt", CaseSortKey.OpenedAt, Descending: true),
        new("openedAt", CaseSortKey.OpenedAt, Descending: false),
        new("status", CaseSortKey.Status, Descending: false),
        new("-status", CaseSortKey.Status, Descending: true),
    ];

    private static readonly Dictionary<string, CaseListSort> ByValue = All.ToDictionary(sort => sort.Value, StringComparer.Ordinal);

    private static readonly Dictionary<CaseStatus, int> Ranks =
        StatusOrder.Select((status, rank) => (status, rank)).ToDictionary(pair => pair.status, pair => pair.rank);

    /// <summary>
    /// Gets the SQL of the generated column <c>cases.status_rank</c>: the position of the status in
    /// <see cref="StatusOrder"/>, over the status names as they are stored.
    /// </summary>
    public static string StatusRankSql
    {
        get
        {
            var sql = new StringBuilder("CASE status");
            for (var rank = 0; rank < StatusOrder.Count; rank++)
            {
                sql.Append(CultureInfo.InvariantCulture, $" WHEN '{StatusOrder[rank]}' THEN {rank}");
            }

            return sql.Append(" END").ToString();
        }
    }

    /// <summary>Finds the order a <c>sort</c> value names; the match is exact (case-sensitive).</summary>
    /// <param name="value">The parameter value.</param>
    /// <param name="sort">The order.</param>
    /// <returns><see langword="true"/> when the value is one of <see cref="All"/>.</returns>
    public static bool TryParse(string value, [NotNullWhen(true)] out CaseListSort? sort) =>
        ByValue.TryGetValue(value, out sort);

    /// <summary>Gets the rank of a status in <see cref="StatusOrder"/>.</summary>
    /// <param name="status">The status.</param>
    /// <returns>Its position, from 0.</returns>
    public static int StatusRank(CaseStatus status) =>
        Ranks.TryGetValue(status, out var rank)
            ? rank
            : throw new ArgumentOutOfRangeException(nameof(status), status, "The status has no rank.");
}
