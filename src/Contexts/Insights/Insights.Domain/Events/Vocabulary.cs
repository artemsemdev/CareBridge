namespace Insights.Domain.Events;

// The values insights reads from other contexts' events, as its own types: the Domain references no other context
// (ADR-014), and the Api maps each contract enum to these by name (ContractMapper), refusing a value it does not know.
// The member order is part of the projection: where two facts about the same thing carry the same timestamp, the later
// member wins (see Join), so a reorder changes the result of a rebuild and needs a new ProjectionVersion.

/// <summary>A case's status, as care-management publishes it.</summary>
public enum CaseStatus
{
    /// <summary>Opened at intake.</summary>
    Open,

    /// <summary>In active follow-up.</summary>
    Active,

    /// <summary>Paused.</summary>
    OnHold,

    /// <summary>Closed.</summary>
    Closed,

    /// <summary>The patient was readmitted.</summary>
    Readmitted,
}

/// <summary>How a milestone was completed.</summary>
public enum CompletionSource
{
    /// <summary>By a coordinator.</summary>
    Manual,

    /// <summary>By a completed task.</summary>
    Task,

    /// <summary>By a completed appointment.</summary>
    Appointment,
}

/// <summary>A milestone's status in insights: planned by the care plan, then completed, skipped or missed.</summary>
public enum MilestoneStatus
{
    /// <summary>Planned by an activated care plan.</summary>
    Planned,

    /// <summary>Missed: past its due date and grace period.</summary>
    Missed,

    /// <summary>Skipped by a coordinator.</summary>
    Skipped,

    /// <summary>Completed, on time or late.</summary>
    Completed,
}

/// <summary>An alert's severity.</summary>
public enum AlertSeverity
{
    /// <summary>Low.</summary>
    Low,

    /// <summary>Medium.</summary>
    Medium,

    /// <summary>High.</summary>
    High,

    /// <summary>Critical.</summary>
    Critical,
}

/// <summary>What raised an alert.</summary>
public enum AlertType
{
    /// <summary>A reading crossed a threshold.</summary>
    Threshold,

    /// <summary>A trend over several readings.</summary>
    Trend,

    /// <summary>A missed care-plan milestone.</summary>
    MissedMilestone,
}

/// <summary>A care task's status, as coordination publishes it.</summary>
public enum CareTaskStatus
{
    /// <summary>Open.</summary>
    Open,

    /// <summary>Being worked on.</summary>
    InProgress,

    /// <summary>Completed.</summary>
    Completed,

    /// <summary>Deferred.</summary>
    Deferred,

    /// <summary>Canceled.</summary>
    Canceled,
}

/// <summary>A care task's priority.</summary>
public enum TaskPriority
{
    /// <summary>Low.</summary>
    Low,

    /// <summary>Medium.</summary>
    Medium,

    /// <summary>High.</summary>
    High,

    /// <summary>Urgent.</summary>
    Urgent,
}

/// <summary>An appointment's status, as coordination publishes it.</summary>
public enum AppointmentStatus
{
    /// <summary>Proposed, not booked.</summary>
    Proposed,

    /// <summary>Booked.</summary>
    Booked,

    /// <summary>Completed.</summary>
    Completed,

    /// <summary>Canceled.</summary>
    Canceled,

    /// <summary>The patient did not come.</summary>
    NoShow,
}

/// <summary>An appointment's type.</summary>
public enum AppointmentType
{
    /// <summary>A follow-up visit.</summary>
    FollowUp,

    /// <summary>Lab work.</summary>
    LabWork,

    /// <summary>A specialist visit.</summary>
    Specialist,
}

/// <summary>The channel a notification went out on.</summary>
public enum NotificationChannel
{
    /// <summary>The in-app inbox.</summary>
    InApp,

    /// <summary>E-mail.</summary>
    Email,
}
