using CareManagement.Domain.Common;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CareManagement.Api.Infrastructure.Persistence;

/// <summary>
/// The value converters of the single-value value objects that are never queried by their parts. The multi-part ones
/// and those the list filters and sorts by (<c>PatientRef</c>, <c>DiagnosisCode</c>, <c>DischargeDate</c>,
/// <c>TemplateRef</c>, <c>MilestoneSource</c>) are complex properties instead, which EF Core can translate member by
/// member.
/// </summary>
internal static class ValueObjectConversions
{
    /// <summary>
    /// A <see cref="Reason"/> as its trimmed text. The properties are optional; EF Core never passes <see langword="null"/>
    /// to a converter, so the column is simply <c>null</c> when there is no reason.
    /// </summary>
    public static ValueConverter<Reason?, string> Reason { get; } = new(
        reason => reason!.Value,
        text => FromStore(Domain.Common.Reason.Create(text, "reason")));

    /// <summary>
    /// Rebuilds a value object from a stored value. Stored values passed the same factory when they were written, so a
    /// refusal means the row was changed outside the application.
    /// </summary>
    /// <typeparam name="T">The value object type.</typeparam>
    /// <param name="result">The factory's result.</param>
    /// <returns>The value object.</returns>
    public static T FromStore<T>(Result<T> result)
        where T : notnull => result switch
        {
            T value => value,
            DomainError error => throw new InvalidOperationException($"A stored {typeof(T).Name} is invalid: {error}."),
        };
}
