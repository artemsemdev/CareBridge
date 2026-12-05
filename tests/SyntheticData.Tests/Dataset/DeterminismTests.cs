using CareBridge.SyntheticData.Dataset;
using SyntheticData.Tests.Support;

namespace SyntheticData.Tests.Dataset;

/// <summary>
/// The generator is deterministic (#99): the same seed and day give the same dataset, in any process; another seed gives
/// another; one patient does not change when more are generated.
/// </summary>
public sealed class DeterminismTests
{
    [Theory]
    [MemberData(nameof(Datasets.SeedsAndDays), MemberType = typeof(Datasets))]
    public void SameSeedAndDay_GiveTheSameDataset(int seed, DateOnly today)
    {
        var first = DemoDatasetGenerator.Generate(seed, today);
        var second = DemoDatasetGenerator.Generate(seed, today);

        Describe(second).ShouldBe(Describe(first));
    }

    [Fact]
    public void AnotherSeed_GivesOtherGeneratedPatients_AndTheSameFixedCaseload()
    {
        var first = DemoDatasetGenerator.Generate(DemoDatasetGenerator.DefaultSeed, Datasets.Today);
        var second = DemoDatasetGenerator.Generate(DemoDatasetGenerator.DefaultSeed + 1, Datasets.Today);

        var fixedCount = FixedCaseload.PatientRefs.Count;
        Describe(second).Take(fixedCount).ShouldBe(Describe(first).Take(fixedCount));
        Describe(second).Skip(fixedCount).ShouldNotBe(Describe(first).Skip(fixedCount));
    }

    [Fact]
    public void MorePatients_LeaveTheFirstOnesAsTheyWere()
    {
        var smaller = DemoDatasetGenerator.Generate(DemoDatasetGenerator.DefaultSeed, Datasets.Today, generatedPatients: 10);
        var larger = DemoDatasetGenerator.Generate(DemoDatasetGenerator.DefaultSeed, Datasets.Today, generatedPatients: 40);

        Describe(larger).Take(smaller.Patients.Count).ShouldBe(Describe(smaller));
    }

    [Fact]
    public void TheDefaultDataset_HasAboutSixtyCases_AcrossEveryTemplate()
    {
        var dataset = Datasets.Default;

        dataset.Seed.ShouldBe(99);
        dataset.Patients.Count.ShouldBe(60);
        dataset.Patients.Select(patient => patient.TemplateCode).Distinct().Order(StringComparer.Ordinal)
            .ShouldBe(CarePlanTemplates.All.Select(template => template.Code).Order(StringComparer.Ordinal));
        dataset.Patients.Select(patient => patient.Outcome.Status).Distinct().Count().ShouldBe(Enum.GetValues<CaseEnd>().Length);
        dataset.Patients.Min(patient => patient.DischargeDate).ShouldBeLessThanOrEqualTo(Datasets.Today.AddDays(-DemoDatasetGenerator.HistoryDays));
    }

    [Fact]
    public void TheMix_IsAFixedFunction_NotARandomizedHash()
    {
        // SplitMix64 of (99 << 32 | 1), kept to 31 bits: the same in every process, unlike HashCode.Combine. A change here
        // changes every generated patient, so the docs and screenshots too.
        DemoDatasetGenerator.Mix(99, 1).ShouldBe(SplitMix31((99UL << 32) | 1));
        DemoDatasetGenerator.Mix(99, 1).ShouldNotBe(DemoDatasetGenerator.Mix(99, 2));
        DemoDatasetGenerator.Mix(99, 1).ShouldNotBe(DemoDatasetGenerator.Mix(100, 1));
        Enumerable.Range(1, 1000).Select(stream => DemoDatasetGenerator.Mix(99, stream)).ShouldAllBe(value => value >= 0);
    }

    /// <summary>The reference SplitMix64 finalizer (Steele, Lea and Flood), the low 31 bits.</summary>
    private static int SplitMix31(ulong state)
    {
        unchecked
        {
            var z = state + 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return (int)((z ^ (z >> 31)) & 0x7FFF_FFFF);
        }
    }

    /// <summary>A text of every value of every patient: records compare their lists by reference.</summary>
    private static List<string> Describe(DemoDataset dataset) =>
    [
        .. dataset.Patients.Select(patient => string.Join(
            " | ",
            patient with
            {
                Milestones = [],
                Readings = [],
                Episodes = [],
                Tasks = [],
                Appointments = [],
            },
            string.Join(";", patient.Milestones),
            string.Join(";", patient.Readings),
            string.Join(";", patient.Episodes),
            string.Join(";", patient.Tasks),
            string.Join(";", patient.Appointments))),
    ];
}
