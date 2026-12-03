namespace Monitoring.Domain.Observations;

/// <summary>Where a reading came from.</summary>
public enum ObservationSource
{
    /// <summary>Typed in by a coordinator or clinician, for example a reading the patient gave over the phone.</summary>
    Manual,

    /// <summary>Sent by a remote-monitoring device or its gateway, usually in a batch.</summary>
    Device,
}
