using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Audit.Domain.Records;

namespace Audit.Domain.Chain;

/// <summary>
/// The SHA-256 hash of an audit record over its canonical form: every stored field plus the previous record's hash, so
/// changing any field of any record, or removing or reordering records, breaks the chain from that record on.
/// </summary>
/// <remarks>
/// <para>
/// <b>Canonical form, version 1.</b> A JSON object without whitespace whose members are, in this order (which is also
/// their ordinal order): <c>actorUserId</c>, <c>caseId</c>, <c>eventId</c>, <c>eventType</c>, <c>eventVersion</c>,
/// <c>hashVersion</c> (the record's, 1), <c>occurredAt</c>, <c>payload</c>, <c>previousHash</c>, <c>recordId</c>, <c>recordedAt</c>,
/// <c>sequence</c>, <c>source</c>, <c>subjectId</c>, <c>subjectType</c>, <c>traceId</c>. Absent values are JSON
/// <c>null</c>; uuids are lowercase with hyphens; instants are <see cref="AuditTime.Format"/>
/// (<c>2026-12-04T09:30:00.123456Z</c>); the payload is embedded as its canonical JSON (<see cref="CanonicalJson"/>).
/// The hash is the lowercase hex SHA-256 of the form's UTF-8 bytes.
/// </para>
/// <para>
/// A change to the form is a new <see cref="Version"/>: records keep the version they were hashed with, and the
/// verifier must keep computing every version it has stored.
/// </para>
/// </remarks>
public static class AuditRecordHash
{
    /// <summary>The version of the canonical form.</summary>
    public const int Version = 1;

    /// <summary>The length of a hash in hex characters.</summary>
    public const int HexLength = 64;

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Computes the hash of a record from its fields, with the canonical form of its <see cref="AuditRecord.HashVersion"/>.</summary>
    /// <param name="record">The record.</param>
    /// <returns>The lowercase hex SHA-256 hash.</returns>
    public static string Compute(AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalForm(record))));
    }

    /// <summary>Returns the canonical form the hash is computed over.</summary>
    /// <param name="record">The record.</param>
    /// <returns>The canonical form.</returns>
    public static string CanonicalForm(AuditRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        // The stored payload is re-canonicalized: jsonb returns it in its own layout. A payload that is no longer JSON
        // (a tampered row) is hashed as a string, so the hash differs instead of the verifier failing.
        var payload = CanonicalJson.TryCanonicalize(record.Payload);

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            WriteGuid(writer, "actorUserId", record.ActorUserId);
            WriteGuid(writer, "caseId", record.CaseId);
            WriteGuid(writer, "eventId", record.EventId);
            writer.WriteString("eventType", record.EventType);
            writer.WriteNumber("eventVersion", record.EventVersion);
            writer.WriteNumber("hashVersion", record.HashVersion);
            writer.WriteString("occurredAt", AuditTime.Format(record.OccurredAt));
            writer.WritePropertyName("payload");
            if (payload is null)
            {
                writer.WriteStringValue(record.Payload);
            }
            else
            {
                writer.WriteRawValue(payload, skipInputValidation: true);
            }

            writer.WriteString("previousHash", record.PreviousHash);
            WriteGuid(writer, "recordId", record.Id);
            writer.WriteString("recordedAt", AuditTime.Format(record.RecordedAt));
            writer.WriteNumber("sequence", record.Sequence);
            writer.WriteString("source", record.Source);
            WriteGuid(writer, "subjectId", record.SubjectId);
            writer.WriteString("subjectType", record.SubjectType);
            if (record.TraceId is null)
            {
                writer.WriteNull("traceId");
            }
            else
            {
                writer.WriteString("traceId", record.TraceId);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteGuid(Utf8JsonWriter writer, string name, Guid? value)
    {
        if (value is { } id)
        {
            writer.WriteString(name, id.ToString("D", CultureInfo.InvariantCulture));
        }
        else
        {
            writer.WriteNull(name);
        }
    }
}
