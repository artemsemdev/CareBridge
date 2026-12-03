using CareManagement.Api.Features.ListCases;
using CareManagement.Domain.Cases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CareManagement.Api.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="Case"/> to the <c>cases</c> table. The aggregate stays persistence-free: EF Core binds its private
/// constructor and private setters, the value objects are complex properties (one column each), the audit columns and
/// the <c>xmin</c> concurrency token are shadow properties, and the statuses are stored as their names (CareBridge
/// conventions).
/// </summary>
/// <remarks>
/// <para>
/// Indexes support the list (<c>GET /api/v1/cases</c>): the keyset of each of its orders (the sort column, then the id),
/// the default order with a status filter, and the prefix search on the patient reference (<c>text_pattern_ops</c>, so
/// <c>LIKE 'PT-0001%'</c> can use the index under any collation). PostgreSQL scans a B-tree index in both directions,
/// so one index serves a sort ascending and descending.
/// </para>
/// <para>
/// The status sort follows the lifecycle, not the alphabet: the generated column <c>status_rank</c>
/// (<see cref="StatusRankProperty"/>, a shadow property the database computes from the status) holds the position of the
/// status in <see cref="CaseListSort.StatusOrder"/>, so the order is a plain indexed column rather than a
/// <c>CASE</c> expression in every query.
/// </para>
/// </remarks>
internal sealed class CaseConfiguration : IEntityTypeConfiguration<Case>
{
    /// <summary>The shadow property of the generated <c>status_rank</c> column.</summary>
    public const string StatusRankProperty = "StatusRank";

    /// <summary>The longest patient reference: <c>PT-</c> and 10 digits.</summary>
    public const int PatientRefMaxLength = 13;

    /// <summary>The longest ICD-10-CM code in dotted form: 3 characters, a dot and 4 more.</summary>
    public const int DiagnosisCodeMaxLength = 8;

    public void Configure(EntityTypeBuilder<Case> builder)
    {
        builder.ToTable("cases");

        // Get-only properties are not mapped by convention, so they are listed here.
        builder.HasKey(@case => @case.Id);
        builder.Property(@case => @case.Id).ValueGeneratedNever();
        builder.Property(@case => @case.OpenedAt);
        builder.Ignore(@case => @case.DomainEvents);

        builder.ComplexProperty(@case => @case.PatientRef, patientRef =>
            patientRef.Property(value => value.Value).HasColumnName("patient_ref").HasMaxLength(PatientRefMaxLength));
        builder.ComplexProperty(@case => @case.PrimaryDiagnosis, diagnosis =>
        {
            diagnosis.Property(value => value.Value).HasColumnName("primary_diagnosis").HasMaxLength(DiagnosisCodeMaxLength);
            diagnosis.Ignore(value => value.Category);
        });
        builder.ComplexProperty(@case => @case.DischargeDate, dischargeDate =>
            dischargeDate.Property(value => value.Value).HasColumnName("discharge_date"));

        builder.Property(@case => @case.HoldReason)
            .HasConversion(ValueObjectConversions.Reason)
            .HasMaxLength(Domain.Common.Reason.MaxLength);

        builder.HasIndex("DischargeDate.Value", nameof(Case.Id))
            .HasDatabaseName("ix_cases_discharge_date_id")
            .IsDescending(true, true);
        builder.HasIndex(nameof(Case.Status), "DischargeDate.Value", nameof(Case.Id))
            .HasDatabaseName("ix_cases_status_discharge_date_id")
            .IsDescending(false, true, true);
        builder.HasIndex("PatientRef.Value")
            .HasDatabaseName("ix_cases_patient_ref")
            .HasOperators("text_pattern_ops");

        // The sorts by opened date and by status (the default sort, by discharge date, uses ix_cases_discharge_date_id).
        builder.Property<int>(StatusRankProperty)
            .HasComputedColumnSql(CaseListSort.StatusRankSql, stored: true);
        builder.HasIndex(nameof(Case.OpenedAt), nameof(Case.Id))
            .HasDatabaseName("ix_cases_opened_at_id")
            .IsDescending(true, true);
        builder.HasIndex(StatusRankProperty, nameof(Case.Id))
            .HasDatabaseName("ix_cases_status_rank_id");
    }
}
