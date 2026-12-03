namespace CareManagement.Domain.Common;

/// <summary>A successful state change: the status before and after the action.</summary>
/// <typeparam name="TStatus">The status type of the state machine.</typeparam>
/// <param name="From">The status before the action.</param>
/// <param name="To">The status after the action.</param>
public readonly record struct Transition<TStatus>(TStatus From, TStatus To)
    where TStatus : struct, Enum;
