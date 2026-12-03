using CareManagement.Domain.CarePlans;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CareManagement.Api.Infrastructure.Persistence;

/// <summary>
/// Maps <see cref="Milestone"/>, an entity inside the <see cref="CarePlan"/> aggregate, to the <c>milestones</c> table.
/// Two shadow properties keep the domain class free of persistence: <see cref="CarePlanIdProperty"/>, the foreign key to
/// the plan, and <see cref="PositionProperty"/>, the milestone's place in the template, because a table has no order
/// and the plan must list its milestones as the template does.
/// </summary>
internal sealed class MilestoneConfiguration : IEntityTypeConfiguration<Milestone>
{
    /// <summary>The shadow foreign key to the plan.</summary>
    public const string CarePlanIdProperty = "CarePlanId";

    /// <summary>The shadow property with the milestone's zero-based position in its plan.</summary>
    public const string PositionProperty = "Position";

    public void Configure(EntityTypeBuilder<Milestone> builder)
    {
        builder.ToTable("milestones");

        // Get-only properties are not mapped by convention, so they are listed here.
        builder.HasKey(milestone => milestone.Id);
        builder.Property(milestone => milestone.Id).ValueGeneratedNever();
        builder.Property(milestone => milestone.Code).HasMaxLength(64);
        builder.Property(milestone => milestone.Title).HasMaxLength(MilestoneDefinition.MaxTitleLength);
        builder.Property(milestone => milestone.Kind);
        builder.Property(milestone => milestone.DueDate);
        builder.Property<int>(PositionProperty);

        builder.ComplexProperty(milestone => milestone.CompletedBy, source =>
        {
            source.Property(value => value.Kind).HasColumnName("completed_by_kind");
            source.Property(value => value.ReferenceId).HasColumnName("completed_by_reference_id");
        });

        builder.Property(milestone => milestone.SkipReason)
            .HasConversion(ValueObjectConversions.Reason)
            .HasMaxLength(Domain.Common.Reason.MaxLength);

        builder.HasIndex(CarePlanIdProperty, PositionProperty).IsUnique();

        // The milestone scheduler's query (DueMilestonesQuery): open milestones by due date. Partial, so the index holds
        // only the milestones that can still move and stays small while resolved milestones pile up.
        builder.HasIndex(nameof(Milestone.DueDate))
            .HasDatabaseName("ix_milestones_open_due_date")
            .HasFilter("status IN ('Pending', 'Due')");
    }

    /// <summary>
    /// Numbers the milestones of every plan that is about to be inserted, in the order of
    /// <see cref="CarePlan.Milestones"/>. Milestones are only ever created with their plan, so an added plan is the only
    /// place new milestones come from. Called by <see cref="CareManagementDbContext"/> before every save.
    /// </summary>
    /// <param name="context">The context.</param>
    public static void NumberNewMilestones(DbContext context)
    {
        foreach (var plan in context.ChangeTracker.Entries<CarePlan>().Where(entry => entry.State == EntityState.Added))
        {
            for (var position = 0; position < plan.Entity.Milestones.Count; position++)
            {
                context.Entry(plan.Entity.Milestones[position]).Property(PositionProperty).CurrentValue = position;
            }
        }
    }
}
