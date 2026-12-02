using System.Buffers.Text;
using System.Security.Cryptography;
using CareBridge.BuildingBlocks.Api;
using CareBridge.BuildingBlocks.Api.Pagination;
using CsCheck;
using Microsoft.AspNetCore.DataProtection;

namespace BuildingBlocks.Api.Tests.Pagination;

/// <summary>
/// Property-based tests (CsCheck, ADR-019 layer 2) for the cursor codec: every key round-trips, and any modified,
/// truncated or re-scoped cursor is rejected. A failure prints a seed; add it as <c>seed:</c> to replay the case.
/// </summary>
public sealed class CursorCodecPropertyTests
{
    private const long Iterations = 500;
    private const string Scope = "widgets";

    private static readonly CursorCodec HmacCodec = new(new HmacCursorProtector(RandomNumberGenerator.GetBytes(32)));
    private static readonly CursorCodec DataProtectionCodec =
        new(new DataProtectionCursorProtector(new EphemeralDataProtectionProvider()));

    private static readonly Gen<string> Text = Gen.String["abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 -_/:.é漢🙂"];

    private static readonly Gen<SortKey> CompositeKeys = Gen.Select(Gen.DateTimeOffset, Gen.Guid, (at, id) => new SortKey(at, id));

    public static TheoryData<string> Codecs => [nameof(HmacCodec), nameof(DataProtectionCodec)];

    [Theory]
    [MemberData(nameof(Codecs))]
    public void LongKeys_RoundTrip(string codecName)
    {
        var codec = Codec(codecName);
        Gen.Long.Sample(key => RoundTrip(codec, key).ShouldBe(key), iter: Iterations);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void GuidKeys_RoundTrip(string codecName)
    {
        var codec = Codec(codecName);
        Gen.Guid.Sample(key => RoundTrip(codec, key).ShouldBe(key), iter: Iterations);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void StringKeys_RoundTrip(string codecName)
    {
        var codec = Codec(codecName);
        Text.Sample(key => RoundTrip(codec, key).ShouldBe(key), iter: Iterations);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void CompositeKeys_RoundTrip(string codecName)
    {
        var codec = Codec(codecName);
        CompositeKeys.Sample(key => RoundTrip(codec, key).ShouldBe(key), iter: Iterations);
    }

    [Fact]
    public void Cursors_AreUrlSafe() =>
        CompositeKeys.Sample(
            key => HmacCodec.Encode(key, Scope).ShouldAllBe(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_'),
            iter: Iterations);

    [Theory]
    [MemberData(nameof(Codecs))]
    public void AnyModifiedByte_IsRejected(string codecName)
    {
        var codec = Codec(codecName);
        Gen.Select(CompositeKeys, Gen.Int[0, int.MaxValue], Gen.Byte[1, 255]).Sample(
            (key, position, mask) =>
            {
                var bytes = Base64Url.DecodeFromChars(codec.Encode(key, Scope));
                bytes[position % bytes.Length] ^= mask;

                codec.TryDecode<SortKey>(Base64Url.EncodeToString(bytes), Scope, out _).ShouldBeFalse();
            },
            iter: Iterations);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void TruncatedCursor_IsRejected(string codecName)
    {
        var codec = Codec(codecName);
        Gen.Select(Gen.Long, Gen.Int[1, int.MaxValue]).Sample(
            (key, cut) =>
            {
                var bytes = Base64Url.DecodeFromChars(codec.Encode(key, Scope));
                var truncated = bytes[..(bytes.Length - 1 - (cut % bytes.Length))];

                codec.TryDecode<long>(Base64Url.EncodeToString(truncated), Scope, out _).ShouldBeFalse();
            },
            iter: Iterations);
    }

    [Theory]
    [MemberData(nameof(Codecs))]
    public void CursorFromAnotherScope_IsRejected(string codecName)
    {
        var codec = Codec(codecName);
        Gen.Select(Gen.Long, Text.Where(scope => !string.IsNullOrWhiteSpace(scope) && scope != Scope)).Sample(
            (key, otherScope) => codec.TryDecode<long>(codec.Encode(key, Scope), otherScope, out _).ShouldBeFalse(),
            iter: Iterations);
    }

    [Fact]
    public void CursorSignedWithAnotherKey_IsRejected()
    {
        var otherCodec = new CursorCodec(new HmacCursorProtector(RandomNumberGenerator.GetBytes(32)));
        Gen.Long.Sample(
            key => otherCodec.TryDecode<long>(HmacCodec.Encode(key, Scope), Scope, out _).ShouldBeFalse(),
            iter: Iterations);
    }

    [Fact]
    public void ArbitraryText_IsRejected() =>
        Text.Sample(cursor => HmacCodec.TryDecode<long>(cursor, Scope, out _).ShouldBeFalse(), iter: Iterations);

    [Fact]
    public void Cursor_WithAnotherKeyType_IsRejected()
    {
        var cursor = HmacCodec.Encode("not-a-number", Scope);

        HmacCodec.TryDecode<long>(cursor, Scope, out _).ShouldBeFalse();
    }

    [Fact]
    public void HmacProtector_WithShortKey_Throws() =>
        Should.Throw<ArgumentException>(() => new HmacCursorProtector(new byte[PaginationOptions.MinimumSigningKeyBytes - 1]));

    private static CursorCodec Codec(string name) => name == nameof(HmacCodec) ? HmacCodec : DataProtectionCodec;

    private static T RoundTrip<T>(CursorCodec codec, T key)
    {
        codec.TryDecode<T>(codec.Encode(key, Scope), Scope, out var decoded).ShouldBeTrue();
        return decoded!;
    }

    private sealed record SortKey(DateTimeOffset At, Guid Id);
}
