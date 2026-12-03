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
}
