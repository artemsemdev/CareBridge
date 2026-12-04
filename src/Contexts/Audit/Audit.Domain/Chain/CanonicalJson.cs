using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Audit.Domain.Chain;

/// <summary>
/// The canonical JSON form of an audit payload: the same JSON value always gives the same text, however it was written.
/// The hash chain covers this form, so a payload that PostgreSQL's <c>jsonb</c> stored and returns in its own layout
/// (keys reordered, whitespace added) hashes exactly as it did when it was appended.
/// </summary>
/// <remarks>
/// <para>The rules, close to RFC 8785 (JSON Canonicalization Scheme) for the values events carry:</para>
/// <list type="bullet">
/// <item><description>No whitespace between tokens.</description></item>
/// <item><description>Object members sorted by name in ordinal (UTF-16 code unit) order; a duplicate name is refused.</description></item>
/// <item><description>Array elements keep their order.</description></item>
/// <item><description>
/// Numbers in their shortest decimal form: no exponent, no trailing zeros after the decimal point, <c>0</c> for
/// <c>-0</c> (so <c>1.50</c>, <c>1.5</c> and <c>15e-1</c> are all <c>1.5</c>). A number outside the range of
/// <see cref="decimal"/> keeps its shortest round-trip <see cref="double"/> form.
/// </description></item>
/// <item><description>
/// Strings escaped only where JSON requires it (quotation mark, reverse solidus, control characters); every other
/// character, including non-ASCII, is written as UTF-8.
/// </description></item>
/// </list>
/// </remarks>
public static class CanonicalJson
{
    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        // Escapes only what JSON requires; a fixed encoder, so the output never depends on the runtime's defaults.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        SkipValidation = false,
    };

    private static readonly JsonDocumentOptions ReaderOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 64,
        AllowDuplicateProperties = true,
    };

    /// <summary>Returns the canonical form of a JSON text, or <see langword="null"/> when the text is not valid JSON.</summary>
    /// <param name="json">The JSON text.</param>
    /// <returns>The canonical text, or <see langword="null"/>.</returns>
    public static string? TryCanonicalize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json, ReaderOptions);
            return Canonicalize(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // A duplicate member name.
            return null;
        }
    }

    /// <summary>Returns the canonical form of a JSON value.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The canonical text.</returns>
    /// <exception cref="InvalidOperationException">An object has two members with the same name.</exception>
    public static string Canonicalize(JsonElement value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            Write(writer, value);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void Write(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                var members = value.EnumerateObject().ToList();
                members.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
                for (var index = 0; index < members.Count; index++)
                {
                    if (index > 0 && string.Equals(members[index - 1].Name, members[index].Name, StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException("A JSON object has two members with the same name.");
                    }

                    writer.WritePropertyName(members[index].Name);
                    Write(writer, members[index].Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var element in value.EnumerateArray())
                {
                    Write(writer, element);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(value.GetString());
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(CanonicalNumber(value), skipInputValidation: true);
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }

    private static string CanonicalNumber(JsonElement value)
    {
        if (decimal.TryParse(value.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            // Dividing by one with 28 decimal places drops the trailing zeros (the smallest scale that holds the value);
            // a decimal's default format never uses an exponent.
            return number == decimal.Zero ? "0" : (number / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
        }

        var real = value.GetDouble();
        return real.ToString("R", CultureInfo.InvariantCulture);
    }
}
