namespace CareManagement.Domain.Common;

/// <summary>
/// The outcome of a domain operation: the value it produced, or the <see cref="DomainError"/> that refused it.
/// A C# 15 union, so a <c>switch</c> over <c>T</c> and <see cref="DomainError"/> is exhaustive without a default arm:
/// <code>
/// var statusCode = @case.Resume(now) switch
/// {
///     Transition&lt;CaseStatus&gt; => 200,
///     DomainError.InvalidTransition => 409,
///     DomainError => 400,
/// };
/// </code>
/// Values convert implicitly, so an operation simply returns either a <typeparamref name="T"/> or an error.
/// <c>default(Result&lt;T&gt;)</c> holds neither and is never returned by the domain.
/// </summary>
/// <typeparam name="T">The type of the value on success.</typeparam>
public union Result<T>(T, DomainError)
    where T : notnull
{
    /// <summary>Gets a value indicating whether the operation succeeded.</summary>
    public bool IsSuccess => Value is T;

    /// <summary>Gets the error, or <see langword="null"/> when the operation succeeded.</summary>
    public DomainError? Error => Value as DomainError;
}
