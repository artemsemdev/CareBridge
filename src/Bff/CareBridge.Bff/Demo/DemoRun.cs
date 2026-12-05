namespace CareBridge.Bff.Demo;

/// <summary>
/// A finished run of the synthetic data generator (#99, tools/SyntheticData): when it completed and the seed of its
/// dataset. The generator inserts the row at the end of a run, the demo reset included; the BFF only reads the latest one
/// for <c>GET /bff/demo/status</c>. Nothing about a patient.
/// </summary>
public sealed class DemoRun
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the seed of the dataset.</summary>
    public int Seed { get; set; }

    /// <summary>Gets or sets when the run completed, in UTC.</summary>
    public DateTimeOffset CompletedAt { get; set; }
}
