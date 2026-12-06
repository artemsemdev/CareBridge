using System.Buffers.Binary;
using Insights.Domain.Projections;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Insights.Api.Infrastructure.Projections;

/// <summary>
/// Serializes the writers of one projection state row (a case, an alert, a task, a milestone, an appointment): before it
/// reads the rows an event changes, <see cref="ProjectionWriter"/> takes a PostgreSQL transaction-level advisory lock on
/// each row's key, so a second writer of a row waits until the first commits, then reads the committed row and merges into
/// it. The lock also covers a row that does not exist yet, which a row lock cannot: two events that both create a row no
/// longer both insert it (#318).
/// </summary>
/// <remarks>
/// <para>
/// A key is the pair (table, row) (<see cref="Key"/>): the table's <see cref="StateTable"/> number, and the row's id
/// folded into 32 bits. Two ids that fold to the same number only make their writers wait for each other, never write the
/// wrong row. The pair form of the advisory locks is a key space of its own, apart from the single-key form of the
/// <see cref="ProjectionGate"/>.
/// </para>
/// <para>
/// The keys of one event are taken in ascending order, after the gate and the archive row and before the daily alert
/// counts, so two writers never wait for each other in a cycle. Every writer of these rows goes through
/// <see cref="ProjectionWriter"/>: the live consumer, and the rebuild's tail, which writes the shadow tables while it holds
/// the gate exclusive.
/// </para>
/// </remarks>
internal static class ProjectionRowLocks
{
    /// <summary>The first half of a row's lock key: one number per state table, never reused.</summary>
    public enum StateTable
    {
        /// <summary><c>case_state</c>.</summary>
        Case = 1,

        /// <summary><c>alert_state</c>.</summary>
        Alert = 2,

        /// <summary><c>task_state</c>.</summary>
        Task = 3,

        /// <summary><c>milestone_state</c>.</summary>
        Milestone = 4,

        /// <summary><c>appointment_state</c>.</summary>
        Appointment = 5,
    }

    /// <summary>Returns the lock keys of the state rows an event changes, distinct and in the order they are taken.</summary>
    /// <param name="changes">One event's changes.</param>
    /// <returns>The keys.</returns>
    public static IReadOnlyList<(int Table, int Row)> KeysOf(ProjectionChanges changes)
    {
        ArgumentNullException.ThrowIfNull(changes);

        List<(int Table, int Row)> keys = [];
        if (changes.Case is { } @case)
        {
            keys.Add(Key(StateTable.Case, @case.CaseId));
        }

        if (changes.Alert is { } alert)
        {
            keys.Add(Key(StateTable.Alert, alert.AlertId));
        }

        if (changes.Task is { } task)
        {
            keys.Add(Key(StateTable.Task, task.TaskId));
        }

        keys.AddRange(changes.Milestones.Select(milestone => Key(StateTable.Milestone, milestone.MilestoneId)));
        if (changes.Appointment is { } appointment)
        {
            keys.Add(Key(StateTable.Appointment, appointment.AppointmentId));
        }

        return [.. keys.Distinct().Order()];
    }

    /// <summary>Returns the lock key of one row.</summary>
    /// <param name="table">The row's table.</param>
    /// <param name="id">The row's id.</param>
    /// <returns>The key: the same for the same row, in every process.</returns>
    public static (int Table, int Row) Key(StateTable table, Guid id)
    {
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes);
        var row = BinaryPrimitives.ReadInt32LittleEndian(bytes)
            ^ BinaryPrimitives.ReadInt32LittleEndian(bytes[4..])
            ^ BinaryPrimitives.ReadInt32LittleEndian(bytes[8..])
            ^ BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]);
        return ((int)table, row);
    }

    /// <summary>Locks the state rows an event changes, until the current transaction ends.</summary>
    /// <param name="database">The database, in the projecting transaction.</param>
    /// <param name="changes">One event's changes.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>A task that completes when every row is locked.</returns>
    public static async Task EnterAsync(DatabaseFacade database, ProjectionChanges changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);

        foreach (var (table, row) in KeysOf(changes))
        {
            await database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({table}, {row})", cancellationToken);
        }
    }
}
