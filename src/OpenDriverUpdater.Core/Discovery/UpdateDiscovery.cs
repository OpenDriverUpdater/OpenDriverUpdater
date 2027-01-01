namespace OpenDriverUpdater.Core.Discovery;

/// <summary>Native report categories; package and Apple OS reports are not driver recommendations.</summary>
public enum UpdateDiscoveryKind { Driver, Firmware, SystemPackage, AppleSystem }
public enum UpdateDiscoveryStatus { Completed, Unavailable, Failed, Partial }

public sealed record UpdateDiscoveryResult(
    string Provider,
    UpdateDiscoveryKind Kind,
    UpdateDiscoveryStatus Status,
    string Output,
    string Note,
    int? NativeExitCode = null);

/// <summary>Only discovery: this boundary does not expose download, install, or elevation.</summary>
public interface IUpdateDiscoveryProvider
{
    string Name { get; }
    UpdateDiscoveryKind Kind { get; }
    bool IsAvailable { get; }
    Task<UpdateDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default);
}
