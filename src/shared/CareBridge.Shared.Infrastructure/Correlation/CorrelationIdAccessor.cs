using System.Diagnostics.CodeAnalysis;

namespace CareBridge.Shared.Infrastructure.Correlation;

public class CorrelationIdAccessor : ICorrelationIdAccessor
{
    private static readonly AsyncLocal<string?> _correlationId = new();

    public string CorrelationId => _correlationId.Value ?? string.Empty;

    [SuppressMessage("Performance", "CA1822:Mark members as static",
        Justification = "Callers resolve the accessor from DI and set the value through the instance, like IHttpContextAccessor.")]
    public void Set(string correlationId)
    {
        _correlationId.Value = correlationId;
    }
}
