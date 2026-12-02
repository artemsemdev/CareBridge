using Contracts.Tests.Catalog;

namespace Contracts.Tests.SelfTests;

/// <summary>The fixture events from tests/Contracts.Fixtures, as two catalogs: the committed and the current "commit".</summary>
internal static class FixtureCatalogs
{
    private static readonly Lazy<EventCatalog> LazyBaseline =
        new(() => new EventCatalog([typeof(ContractFixture.Baseline.ParcelDispatched).Assembly]));

    private static readonly Lazy<EventCatalog> LazyCurrent =
        new(() => new EventCatalog([typeof(ContractFixture.Current.ParcelDispatched).Assembly]));

    public static EventCatalog Baseline => LazyBaseline.Value;

    public static EventCatalog Current => LazyCurrent.Value;
}
