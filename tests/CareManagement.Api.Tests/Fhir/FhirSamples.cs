using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using CareManagement.Api.Features.Fhir;
using Hl7.Fhir.Model;

namespace CareManagement.Api.Tests.Fhir;

/// <summary>
/// The synthetic discharge Bundles of <c>samples/fhir</c> (#114): the files at the top are meant to be accepted, the files
/// in <c>samples/fhir/invalid</c> to be refused. Their discharge dates are fixed, so a test that runs them as committed
/// pins the clock at <see cref="AsOf"/>; a test against the running API, which has the real clock, moves each Bundle's
/// encounter period by the days since <see cref="AsOf"/> (<see cref="Recent"/>).
/// </summary>
internal static class FhirSamples
{
    /// <summary>The date the samples were written for: every valid sample's discharge is within 365 days before it.</summary>
    public static readonly DateOnly AsOfDate = new(2026, 12, 6);

    private static readonly Lazy<string> LazyFolder = new(FindFolder);

    /// <summary>Gets <see cref="AsOfDate"/> at noon UTC, the clock the samples are checked with as committed.</summary>
    public static DateTimeOffset AsOf => new(AsOfDate.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

    /// <summary>Gets the folder <c>samples/fhir</c>.</summary>
    public static string Folder => LazyFolder.Value;

    /// <summary>Gets the file names of the samples meant to be accepted.</summary>
    public static IReadOnlyList<string> Valid =>
        [.. Directory.GetFiles(Folder, "*.json").Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal)];

    /// <summary>Gets the file names of the samples meant to be refused, relative to <see cref="Folder"/>.</summary>
    public static IReadOnlyList<string> Invalid =>
        [.. Directory.GetFiles(Path.Combine(Folder, "invalid"), "*.json").Select(path => $"invalid/{Path.GetFileName(path)}").Order(StringComparer.Ordinal)];

    /// <summary>Gets the valid samples as theory data.</summary>
    public static TheoryData<string> ValidCases => [.. Valid];

    /// <summary>Reads a sample's bytes.</summary>
    /// <param name="name">The file name, relative to <see cref="Folder"/>.</param>
    /// <returns>The UTF-8 JSON.</returns>
    public static byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(Folder, name));

    /// <summary>Reads a sample as a Bundle.</summary>
    /// <param name="name">The file name, relative to <see cref="Folder"/>.</param>
    /// <returns>The Bundle.</returns>
    public static Bundle Bundle(string name) => FhirJson.Deserialize<Bundle>(File.ReadAllText(Path.Combine(Folder, name)));

    /// <summary>
    /// A sample for the running API: its encounter period moved forward by the days from <see cref="AsOfDate"/> to today,
    /// so the discharge keeps its age, and, if given, another patient reference, so the test finds exactly its own case.
    /// </summary>
    /// <param name="name">The file name.</param>
    /// <param name="patientRef">The patient reference to use, or <see langword="null"/> to keep the sample's.</param>
    /// <returns>The Bundle as FHIR JSON.</returns>
    public static string Recent(string name, string? patientRef = null)
    {
        // As JSON, not as a Firely Bundle, so an invalid sample stays exactly as invalid as it is.
        var bundle = JsonNode.Parse(Bytes(name)).ShouldNotBeNull();
        var shift = DateOnly.FromDateTime(DateTime.UtcNow).DayNumber - AsOfDate.DayNumber;
        foreach (var resource in bundle["entry"]?.AsArray().Select(entry => entry?["resource"]).OfType<JsonNode>() ?? [])
        {
            switch (resource["resourceType"]?.GetValue<string>())
            {
                case "Encounter" when resource["period"] is JsonObject period:
                    Shift(period, "start", shift);
                    Shift(period, "end", shift);
                    break;
                case "Patient" when patientRef is not null:
                    var identifier = resource["identifier"]!.AsArray()
                        .Single(identifier => identifier?["system"]?.GetValue<string>() == FhirConventions.PatientRefSystem)!;
                    identifier["value"] = patientRef;
                    break;
            }
        }

        return bundle.ToJsonString();
    }

    /// <summary>A FHIR JSON request body.</summary>
    /// <param name="json">The JSON.</param>
    /// <param name="mediaType">The media type.</param>
    /// <returns>The content.</returns>
    public static StringContent Content(string json, string mediaType = FhirConventions.MediaType)
    {
        var content = new StringContent(json);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return content;
    }

    private static void Shift(JsonObject period, string property, int days)
    {
        if (period[property]?.GetValue<string>() is not { } value || days == 0)
        {
            return;
        }

        // A FHIR dateTime starts with its date (YYYY-MM-DD); the time and offset after it stay as they are.
        var date = DateOnly.ParseExact(value[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(days);
        period[property] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + value[10..];
    }

    private static string FindFolder()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CareBridge.slnx")))
            {
                return Path.Combine(directory.FullName, "samples", "fhir");
            }
        }

        throw new InvalidOperationException("Run the tests from the repository: CareBridge.slnx was not found.");
    }
}
