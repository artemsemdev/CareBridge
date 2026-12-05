namespace CareBridge.SyntheticData.Dataset;

/// <summary>The demo caseload's fixed case ids (docs/developer/demo-data.md).</summary>
internal static class DemoCaseIds
{
    /// <summary>
    /// The fixed case id of a synthetic patient: <c>0190d000-0000-7000-8000-</c> and the reference's six digits padded to
    /// twelve. <c>PT-900001</c> is <c>0190d000-0000-7000-8000-000000900001</c>, the id care management's demo seeder and the
    /// device simulator use too. The generated patients follow the same rule, so the whole dataset has fixed ids.
    /// </summary>
    /// <param name="patientRef">The synthetic patient reference, <c>PT-</c> and six digits.</param>
    /// <returns>The case id.</returns>
    public static Guid CaseIdOf(string patientRef)
    {
        ArgumentNullException.ThrowIfNull(patientRef);
        return Guid.Parse($"0190d000-0000-7000-8000-{patientRef["PT-".Length..].PadLeft(12, '0')}");
    }
}
