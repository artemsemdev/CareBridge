using CareBridge.BuildingBlocks.Data.Conventions;
using CareManagement.Domain.CarePlans;
using CareManagement.Domain.Cases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CareManagement.Api.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="CarePlan"/> to the <c>care_plans</c> table and its milestones, through the private
/// <c>_milestones</c> field, to <c>milestones</c> (<see cref="MilestoneConfiguration"/>). The plan references its case
/// by id with a foreign key; the two aggregates are loaded and saved separately, in one transaction when a policy changes
/// both.
/// </summary>
internal sealed class CarePlanConfiguration : IEntityTypeConfiguration<CarePlan>
{
    public void Configure(EntityTypeBuilder<CarePlan> builder)
    {
        builder.ToTable("care_plans");

        // Get-only properties are not mapped by convention, so they are listed here.
        builder.HasKey(plan => plan.Id);
        builder.Property(plan => plan.Id).ValueGeneratedNever();
        builder.Property(plan => plan.CaseId);
        builder.Property(plan => plan.CreatedAt);
        builder.Ignore(plan => plan.DomainEvents);

        builder.ComplexProperty(plan => plan.Template, template =>
        {
            template.Property(value => value.Code).HasColumnName("template_code").HasMaxLength(64);
            template.Property(value => value.Version).HasColumnName("template_version");
        });

        builder.Property(plan => plan.CancellationReason)
            .HasConversion(ValueObjectConversions.Reason)
            .HasMaxLength(Domain.Common.Reason.MaxLength);

        builder.HasOne<Case>()
            .WithMany()
            .HasForeignKey(plan => plan.CaseId)
            .OnDelete(DeleteBehavior.Restrict);

        // The milestones belong to the plan: saved and deleted with it, never on their own.
        builder.HasMany(plan => plan.Milestones)
            .WithOne()
            .HasForeignKey(MilestoneConfiguration.CarePlanIdProperty)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(plan => plan.Milestones)
            .HasField("_milestones")
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }

    /// <summary>
    /// Makes the plan's row the version of the whole aggregate: when a milestone changes, its plan is updated too, so
    /// the plan's <c>xmin</c> (its ETag) moves with every change to the plan or any of its milestones, and EF Core's
    /// <c>WHERE xmin = ...</c> on the plan catches a concurrent change to <em>another</em> milestone of the same plan.
    /// Without it, two coordinators could complete the last two open milestones at the same time, each would see the
    /// other one still open, and the plan would never complete. Called by <see cref="CareManagementDbContext"/> before
    /// every save; the auditing interceptor then sets the plan's <c>updated_at</c>.
    /// </summary>
    /// <param name="context">The context.</param>
    public static void VersionPlansWithChangedMilestones(DbContext context)
    {
        // Entries() detects changes first, so milestones changed through their private setters are Modified here.
        var changedPlans = context.ChangeTracker.Entries<Milestone>()
            .Where(entry => entry.State == EntityState.Modified)
            .Select(entry => entry.Property<Guid>(MilestoneConfiguration.CarePlanIdProperty).CurrentValue)
            .ToHashSet();
        if (changedPlans.Count == 0)
        {
            return;
        }

        foreach (var plan in context.ChangeTracker.Entries<CarePlan>())
        {
            if (plan.State == EntityState.Unchanged && changedPlans.Contains(plan.Entity.Id))
            {
                plan.Property(AuditColumns.UpdatedAt).IsModified = true;
            }
        }
    }
}
