namespace ArchFixture.Alpha.Domain;

/// <summary>A clean aggregate: it depends only on the base class library.</summary>
public sealed class AlphaWidget(Guid id, string name)
{
    public Guid Id { get; } = id;

    public string Name { get; } = name;
}
