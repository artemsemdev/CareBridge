using Bogus;

namespace CareBridge.BuildingBlocks.Testing.Data;

/// <summary>
/// Base class for test data builders (test strategy §5.3). A builder creates a valid object with sensible,
/// seeded synthetic defaults; a test sets only the values it cares about, which keeps the reason for the test
/// visible.
/// </summary>
/// <typeparam name="TSelf">The concrete builder type, so <c>With...</c> methods can be chained.</typeparam>
/// <typeparam name="T">The type the builder creates.</typeparam>
/// <remarks>
/// <para>Conventions:</para>
/// <list type="bullet">
/// <item>Name builders <c>A&lt;Type&gt;</c> or <c>An&lt;Type&gt;</c> (<c>APatient</c>), with a static entry point
/// that reads as a sentence: <c>APatient.Default().WithMrn("SYN-000123").Build()</c>.</item>
/// <item>Draw every default from the <see cref="Faker"/> passed to <see cref="Create"/>, never from
/// <see cref="Random.Shared"/>, <c>Guid.NewGuid()</c> or the wall clock. <see cref="Build"/> creates a fresh faker
/// from <see cref="Seed"/> each time, so a builder always builds the same object.</item>
/// <item>In <see cref="Create"/>, draw <i>all</i> defaults first and then apply the values set with
/// <c>With...</c>, so that overriding one value never changes another.</item>
/// <item>Keep defaults valid. A builder that needs arguments to produce a valid object is a design smell.</item>
/// <item>Put named, reusable scenarios in an Object Mother (<see cref="Patients"/>), not in tests.</item>
/// </list>
/// </remarks>
public abstract class Builder<TSelf, T>
    where TSelf : Builder<TSelf, T>
{
    /// <summary>Initializes a new instance of the <see cref="Builder{TSelf, T}"/> class.</summary>
    /// <param name="seed">The seed for the default values.</param>
    protected Builder(int seed = SyntheticData.DefaultSeed)
    {
        Seed = seed;
    }

    /// <summary>Gets the seed the defaults are drawn from.</summary>
    public int Seed { get; private set; }

    /// <summary>Changes the seed the defaults are drawn from. Values set with <c>With...</c> methods are kept.</summary>
    /// <param name="seed">The new seed.</param>
    /// <returns>This builder.</returns>
    public TSelf WithSeed(int seed) => With(() => Seed = seed);

    /// <summary>Creates the object from a faker seeded with <see cref="Seed"/>.</summary>
    /// <returns>A new object. Building twice gives two equal objects.</returns>
    public T Build() => Create(SyntheticData.CreateFaker(Seed));

    /// <summary>
    /// Creates several objects. Object <c>i</c> is built with the seed <see cref="Seed"/> + <c>i</c>, so they
    /// differ from each other but the list is the same on every run.
    /// </summary>
    /// <param name="count">The number of objects.</param>
    /// <returns>The objects.</returns>
    public IReadOnlyList<T> BuildMany(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        return [.. Enumerable.Range(0, count).Select(index => Create(SyntheticData.CreateFaker(Seed + index)))];
    }

    /// <summary>Creates the object: draws every default from <paramref name="faker"/>, then applies the overrides.</summary>
    /// <param name="faker">A faker seeded for this object.</param>
    /// <returns>A new object.</returns>
    protected abstract T Create(Faker faker);

    /// <summary>Applies a change and returns this builder, for concise <c>With...</c> methods.</summary>
    /// <param name="change">The change to apply.</param>
    /// <returns>This builder.</returns>
    protected TSelf With(Action change)
    {
        ArgumentNullException.ThrowIfNull(change);
        change();
        return (TSelf)this;
    }
}
