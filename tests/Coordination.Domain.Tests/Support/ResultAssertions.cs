using Coordination.Domain.Common;

namespace Coordination.Domain.Tests.Support;

/// <summary>Shouldly-style assertions for the domain's union results.</summary>
internal static class ResultAssertions
{
    /// <summary>Asserts that the operation succeeded and returns its value.</summary>
    public static T ShouldSucceed<T>(this Result<T> result)
        where T : notnull =>
        result.Value.ShouldBeOfType<T>($"Expected success but got {result.Value}.");

    /// <summary>Asserts that the operation failed with a validation error on <paramref name="field"/> and returns it.</summary>
    public static DomainError.ValidationFailed ShouldFailOn<T>(this Result<T> result, string field)
        where T : notnull
    {
        var error = result.Value.ShouldBeOfType<DomainError.ValidationFailed>($"Expected a validation error on {field} but got {result.Value}.");
        error.Field.ShouldBe(field);
        return error;
    }

    /// <summary>Asserts that the operation failed with an error of a kind and returns it.</summary>
    public static TError ShouldFailWith<T, TError>(this Result<T> result)
        where T : notnull
        where TError : DomainError =>
        result.Value.ShouldBeOfType<TError>($"Expected {typeof(TError).Name} but got {result.Value}.");
}
