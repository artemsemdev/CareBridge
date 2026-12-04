using CareBridge.BuildingBlocks.Data.Conventions;
using Coordination.Domain.Appointments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Coordination.Api.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="Appointment"/> to the <c>appointments</c> table. The aggregate stays persistence-free: EF Core binds its
/// private constructor and properties, enums are stored as their names (CareBridge conventions), and the audit columns and
/// the <c>xmin</c> token (the appointment's ETag) are shadow properties.
/// </summary>
/// <remarks>
/// <para>Indexes, each for a query of <c>GET /api/v1/appointments</c>:</para>
/// <list type="bullet">
///   <item><c>ix_appointments_schedule</c> (<c>scheduled_at</c>, <c>id</c>): the list order and its keyset cursor, and a
///   time range (<c>from</c>, <c>to</c>) over every case.</item>
///   <item><c>ix_appointments_case_id_schedule</c> (<c>case_id</c>, <c>scheduled_at</c>, <c>id</c>): a case's appointments
///   in the same order, with or without a time range.</item>
/// </list>
/// <para>
/// The missed-appointment check needs no index: it is a scheduled message per booking that loads its appointment by key,
/// not a scan for overdue rows.
/// </para>
/// </remarks>
internal sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ToTable("appointments");

        builder.HasKey(appointment => appointment.Id);
        builder.Property(appointment => appointment.Id).ValueGeneratedNever();
        builder.Property(appointment => appointment.CaseId);
        builder.Property(appointment => appointment.Type).HasMaxLength(16);
        builder.Property(appointment => appointment.Status).HasMaxLength(16);
        builder.Property(appointment => appointment.ScheduledAt);
        builder.Property(appointment => appointment.DurationMinutes);
        builder.Property(appointment => appointment.Location).HasMaxLength(Appointment.MaxLocationLength);
        builder.Property(appointment => appointment.MilestoneId);
        builder.Property(appointment => appointment.ProposedAt);
        builder.Property(appointment => appointment.BookedAt);
        builder.Property(appointment => appointment.BookedBy).HasMaxLength(AuditColumns.ActorMaxLength);
        builder.Property(appointment => appointment.MissedAfter);
        builder.Property(appointment => appointment.MissedAt);
        builder.Property(appointment => appointment.MissedReason).HasMaxLength(16);
        builder.Property(appointment => appointment.CompletedAt);
        builder.Property(appointment => appointment.CompletedBy).HasMaxLength(AuditColumns.ActorMaxLength);
        builder.Property(appointment => appointment.CanceledAt);
        builder.Property(appointment => appointment.CanceledBy).HasMaxLength(AuditColumns.ActorMaxLength);
        builder.Property(appointment => appointment.NoShowAt);
        builder.Property(appointment => appointment.NoShowBy).HasMaxLength(AuditColumns.ActorMaxLength);
        builder.Ignore(appointment => appointment.DomainEvents);
        builder.Ignore(appointment => appointment.IsClosed);

        builder.HasIndex(appointment => new { appointment.ScheduledAt, appointment.Id })
            .HasDatabaseName("ix_appointments_schedule");
        builder.HasIndex(appointment => new { appointment.CaseId, appointment.ScheduledAt, appointment.Id })
            .HasDatabaseName("ix_appointments_case_id_schedule");
    }
}
