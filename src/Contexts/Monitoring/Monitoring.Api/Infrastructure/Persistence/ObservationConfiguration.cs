using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Monitoring.Domain.Common;
using Monitoring.Domain.Observations;

namespace Monitoring.Api.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="Observation"/> to the <c>observations</c> table. The aggregate stays persistence-free: EF Core binds
/// its private constructor and get-only properties, the type is stored as its LOINC code, the source as its name
/// (CareBridge conventions), and the audit columns and the <c>xmin</c> token are shadow properties. Observations are
/// never updated, so <c>created_by</c> records who ingested each one: the coordinator, the clinician or, from #73, the
/// device feed.
/// </summary>
/// <remarks>
/// <para>
/// <c>value</c> is <c>numeric(6,2)</c>: every plausible range ends below 10,000 and a value has at most two decimal places
/// (<see cref="Measurement.MaxDecimalPlaces"/>), so the column holds exactly what was accepted. The unit is stored with
/// the value although the type determines it today, so a row stays readable if the catalog ever changes a unit.
/// </para>
/// <para>
/// Two indexes serve the case's history (<c>GET /api/v1/cases/{caseId}/observations</c>), newest reading first, and the
/// per-type windows the rules engine reads (#70): the case, then the effective time and the id (the list's keyset), with
/// and without the code in between.
/// </para>
/// </remarks>
internal sealed class ObservationConfiguration : IEntityTypeConfiguration<Observation>
{
    /// <summary>The longest LOINC code: 7 digits, a hyphen and a check digit.</summary>
    public const int CodeMaxLength = 10;

    /// <summary>The longest UCUM unit the column accepts.</summary>
    public const int UnitMaxLength = 16;

    /// <summary>The value precision: 6 digits, 2 of them after the decimal point.</summary>
    public const int ValuePrecision = 6;

    /// <summary>An <see cref="ObservationType"/> as its LOINC code.</summary>
    public static ValueConverter<ObservationType, string> TypeConverter { get; } = new(
        type => type.Code,
        code => FromStore(ObservationType.FromCode(code)));

    public void Configure(EntityTypeBuilder<Observation> builder)
    {
        builder.ToTable("observations");

        // Get-only properties are not mapped by convention, so they are listed here.
        builder.HasKey(observation => observation.Id);
        builder.Property(observation => observation.Id).ValueGeneratedNever();
        builder.Property(observation => observation.CaseId);
        builder.Property(observation => observation.Type)
            .HasColumnName("code")
            .HasConversion(TypeConverter)
            .HasMaxLength(CodeMaxLength);
        builder.Property(observation => observation.Value).HasPrecision(ValuePrecision, Measurement.MaxDecimalPlaces);
        builder.Property(observation => observation.Unit).HasMaxLength(UnitMaxLength);
        builder.Property(observation => observation.EffectiveAt);
        builder.Property(observation => observation.Source);
        builder.Property(observation => observation.RecordedAt);
        builder.Ignore(observation => observation.DomainEvents);

        builder.HasIndex(observation => new { observation.CaseId, observation.EffectiveAt, observation.Id })
            .HasDatabaseName("ix_observations_case_id_effective_at_id")
            .IsDescending(false, true, true);
        builder.HasIndex(observation => new { observation.CaseId, observation.Type, observation.EffectiveAt, observation.Id })
            .HasDatabaseName("ix_observations_case_id_code_effective_at_id")
            .IsDescending(false, false, true, true);
    }

    /// <summary>
    /// Rebuilds a value from a stored one through the domain factory that accepted it when it was written. A refusal
    /// means the row was changed outside the application.
    /// </summary>
    /// <typeparam name="T">The value type.</typeparam>
    /// <param name="result">The factory's result.</param>
    /// <returns>The value.</returns>
    private static T FromStore<T>(Result<T> result)
        where T : notnull => result switch
        {
            T value => value,
            DomainError error => throw new InvalidOperationException($"A stored {typeof(T).Name} is invalid: {error}."),
        };
}
