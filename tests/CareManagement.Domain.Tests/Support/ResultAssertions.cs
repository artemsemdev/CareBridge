using System.Runtime.CompilerServices;
using CareManagement.Domain.Common;

namespace CareManagement.Domain.Tests.Support;

/// <summary>Shouldly-style assertions for the domain's union results.</summary>
internal static class ResultAssertions
{
    /// <summary>Asserts that the operation succeeded and returns its value.</summary>
    public static T ShouldSucceed<T>(this Result<T> result)
        where T : notnull =>
        result.Value.ShouldBeOfType<T>($"Expected success but got {result.Value}.");

    /// <summary>Asserts that a union holds a value of the given case type and returns it.</summary>
    public static TCase ShouldBeCase<TCase>(this IUnion result) =>
        result.Value.ShouldBeOfType<TCase>($"Expected {typeof(TCase).Name} but got {result.Value}.");

    /// <summary>Asserts that the operation failed with an error of the given kind and returns it.</summary>
    public static TError ShouldFailWith<TError>(this IUnion result)
        where TError : DomainError =>
        result.ShouldBeCase<TError>();
}
