namespace CareBridge.BuildingBlocks.Messaging;

/// <summary>
/// Thrown by a handler for a failure that retrying cannot fix, such as a message that violates its contract or refers
/// to data that will never exist. The error policy dead-letters it immediately, without retries (ADR-016 §3).
/// </summary>
public class NonTransientMessageException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="NonTransientMessageException"/> class.</summary>
    public NonTransientMessageException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NonTransientMessageException"/> class.</summary>
    /// <param name="message">What is wrong with the message. Never include PHI.</param>
    public NonTransientMessageException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="NonTransientMessageException"/> class.</summary>
    /// <param name="message">What is wrong with the message. Never include PHI.</param>
    /// <param name="innerException">The underlying error.</param>
    public NonTransientMessageException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }
}
