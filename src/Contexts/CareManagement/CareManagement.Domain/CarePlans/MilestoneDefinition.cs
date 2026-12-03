using CareManagement.Domain.Cases;
using CareManagement.Domain.Common;

namespace CareManagement.Domain.CarePlans;

/// <summary>
/// One milestone of a template, instantiated for a case: a code, a display title, a kind and a due date. The caller
/// computes the due date, usually as an offset from the discharge date (<see cref="DueAfterDischarge"/>).
/// </summary>
public sealed record MilestoneDefinition
{
    /// <summary>The maximum length of a title, after trimming.</summary>
    public const int MaxTitleLength = 200;

    /// <summary>The largest offset from the discharge date, in days, that <see cref="DueAfterDischarge"/> accepts.</summary>
    public const int MaxDaysAfterDischarge = 365;

    private MilestoneDefinition(string code, string title, MilestoneKind kind, DateOnly dueDate)
    {
        Code = code;
        Title = title;
        Kind = kind;
        DueDate = dueDate;
    }

    /// <summary>Gets the milestone code from the template, for example <c>follow-up-call</c>. Events carry this, not the title.</summary>
    public string Code { get; }

    /// <summary>Gets the display title from the template, for example "Follow-up call within 48 hours". Never in events.</summary>
    public string Title { get; }

    /// <summary>Gets what kind of follow-up the milestone asks for.</summary>
    public MilestoneKind Kind { get; }

    /// <summary>Gets the date the milestone falls due.</summary>
    public DateOnly DueDate { get; }

    /// <summary>Creates a milestone definition with an explicit due date.</summary>
    /// <param name="code">The milestone code, lower-case kebab-case.</param>
    /// <param name="title">The display title, 1 to <see cref="MaxTitleLength"/> characters after trimming.</param>
    /// <param name="kind">The kind of follow-up.</param>
    /// <param name="dueDate">The due date.</param>
    /// <returns>The definition, or <see cref="DomainError.ValidationFailed"/>.</returns>
    public static Result<MilestoneDefinition> Create(string? code, string? title, MilestoneKind kind, DateOnly dueDate)
    {
        var trimmedCode = code?.Trim() ?? string.Empty;
        if (!CodeFormat.IsValid(trimmedCode))
        {
            return new DomainError.ValidationFailed(
                "milestoneCode",
                $"A milestone code is lower-case kebab-case of at most {CodeFormat.MaxLength} characters.");
        }

        var trimmedTitle = title?.Trim();
        if (string.IsNullOrEmpty(trimmedTitle) || trimmedTitle.Length > MaxTitleLength)
        {
            return new DomainError.ValidationFailed("milestoneTitle", $"A milestone title is 1 to {MaxTitleLength} characters.");
        }

        if (!Enum.IsDefined(kind))
        {
            return new DomainError.ValidationFailed("milestoneKind", "The milestone kind is not a known kind.");
        }

        return new MilestoneDefinition(trimmedCode, trimmedTitle, kind, dueDate);
    }

    /// <summary>Creates a milestone definition that falls due a number of days after discharge.</summary>
    /// <param name="code">The milestone code, lower-case kebab-case.</param>
    /// <param name="title">The display title.</param>
    /// <param name="kind">The kind of follow-up.</param>
    /// <param name="dischargeDate">The case's discharge date.</param>
    /// <param name="days">Days after discharge, 0 to <see cref="MaxDaysAfterDischarge"/>.</param>
    /// <returns>The definition, or <see cref="DomainError.ValidationFailed"/>.</returns>
    public static Result<MilestoneDefinition> DueAfterDischarge(
        string? code,
        string? title,
        MilestoneKind kind,
        DischargeDate dischargeDate,
        int days)
    {
        ArgumentNullException.ThrowIfNull(dischargeDate);

        if (days is < 0 or > MaxDaysAfterDischarge)
        {
            return new DomainError.ValidationFailed(
                "dueAfterDays",
                $"A milestone falls due 0 to {MaxDaysAfterDischarge} days after discharge.");
        }

        return Create(code, title, kind, dischargeDate.AddDays(days));
    }
}
