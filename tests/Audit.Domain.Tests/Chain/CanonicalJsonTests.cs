using System.Text.Json;
using Audit.Domain.Chain;

namespace Audit.Domain.Tests.Chain;

/// <summary>
/// The canonical JSON of a payload: the form the hash covers, so it must not change when PostgreSQL's jsonb stores the
/// payload in its own layout (keys reordered, whitespace dropped, numbers rewritten).
/// </summary>
public sealed class CanonicalJsonTests
{
    [Theory]
    [InlineData("""{"b":1,"a":2}""", """{"a":2,"b":1}""")]
    [InlineData("""{ "a" : [ 3 , 2 , 1 ] }""", """{"a":[3,2,1]}""")]
    [InlineData("""{"z":{"y":true,"x":null}}""", """{"z":{"x":null,"y":true}}""")]
    [InlineData("""{"n":1.0}""", """{"n":1}""")]
    [InlineData("""{"n":1.50}""", """{"n":1.5}""")]
    [InlineData("""{"n":1e2}""", """{"n":100}""")]
    [InlineData("""{"n":-0.0}""", """{"n":0}""")]
    [InlineData("""{"s":"café <b> & \"q\""}""", """{"s":"café <b> & \"q\""}""")]
    [InlineData("""{"B":1,"a":2,"_":3}""", """{"B":1,"_":3,"a":2}""")]
    public void Canonicalize_SortsKeysOrdinally_DropsWhitespace_AndNormalizesNumbersAndStrings(string json, string canonical) =>
        CanonicalJson.TryCanonicalize(json).ShouldBe(canonical);

    [Fact]
    public void Canonicalize_IsIdempotent()
    {
        const string json = """{"severity":"critical","alertId":"019a8f3e-5f10-7c22-8b11-2a4c6e8f0b13","n":[1.10,{"k":"v"}]}""";

        var once = CanonicalJson.TryCanonicalize(json)!;

        CanonicalJson.TryCanonicalize(once).ShouldBe(once);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData(null)]
    public void TryCanonicalize_NotJson_ReturnsNull(string? json) =>
        CanonicalJson.TryCanonicalize(json).ShouldBeNull();

    [Fact]
    public void Canonicalize_DuplicateProperty_Throws()
    {
        using var document = JsonDocument.Parse("""{"a":1,"a":2}""", new JsonDocumentOptions { AllowDuplicateProperties = true });

        Should.Throw<InvalidOperationException>(() => CanonicalJson.Canonicalize(document.RootElement));
    }

    [Fact]
    public void Canonicalize_HugeNumber_KeepsItsValue()
    {
        CanonicalJson.TryCanonicalize("""{"n":12345678901234567890123456789012345}""").ShouldBe("""{"n":1.234567890123457E+34}""");
    }
}
