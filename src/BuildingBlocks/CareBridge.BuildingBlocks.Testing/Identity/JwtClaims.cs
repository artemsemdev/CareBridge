using System.Text.Json;

namespace CareBridge.BuildingBlocks.Testing.Identity;

/// <summary>
/// The payload of a JWT, read without validating the signature. The tests check what Keycloak issues; the services
/// validate tokens with JwtBearer (#50).
/// </summary>
public sealed class JwtClaims
{
    private readonly JsonElement _payload;

    private JwtClaims(JsonElement payload) => _payload = payload;

    /// <summary>Reads the payload of a compact JWS.</summary>
    /// <param name="jwt">The token.</param>
    /// <returns>The claims.</returns>
    public static JwtClaims Parse(string jwt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jwt);

        var segments = jwt.Split('.');
        if (segments.Length != 3)
        {
            throw new FormatException("A JWT has three segments.");
        }

        var payload = segments[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
        return new JwtClaims(document.RootElement.Clone());
    }

    /// <summary>Gets a string claim.</summary>
    /// <param name="name">The claim name.</param>
    /// <returns>The value, or <see langword="null"/> if the claim is missing.</returns>
    public string? GetString(string name) =>
        _payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>Gets a claim that may be a single string or an array of strings, such as <c>aud</c> or <c>roles</c>.</summary>
    /// <param name="name">The claim name.</param>
    /// <returns>The values; empty if the claim is missing.</returns>
    public IReadOnlyList<string> GetStrings(string name)
    {
        if (!_payload.TryGetProperty(name, out var value))
        {
            return [];
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => [value.GetString()!],
            JsonValueKind.Array => [.. value.EnumerateArray().Select(item => item.GetString()!)],
            _ => throw new FormatException($"The claim '{name}' is neither a string nor an array."),
        };
    }
}
