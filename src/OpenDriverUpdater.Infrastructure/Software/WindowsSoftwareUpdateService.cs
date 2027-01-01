using OpenDriverUpdater.Core.Interfaces;
using OpenDriverUpdater.Core.Models;

namespace OpenDriverUpdater.Infrastructure.Software;

/// <summary>WinGet is authoritative when present. A missing executable permits native inventory only.</summary>
public sealed class WindowsSoftwareUpdateService : ISoftwareUpdateService
{
    private readonly ISoftwareUpdateService _winget;
    private readonly Func<string?> _resolveWinget;
    private readonly Func<CancellationToken, Task<SoftwareInventorySnapshot>> _readRegistry;

    public WindowsSoftwareUpdateService(ILoggerService logger)
        : this(new WingetSoftwareUpdateService(logger), WingetSoftwareUpdateService.ResolveWingetPath,
            ct => WindowsRegistrySoftwareInventory.ReadAsync(logger, ct)) { }

    internal WindowsSoftwareUpdateService(ISoftwareUpdateService winget, Func<string?> resolveWinget,
        Func<CancellationToken, Task<SoftwareInventorySnapshot>> readRegistry)
    {
        _winget = winget;
        _resolveWinget = resolveWinget;
        _readRegistry = readRegistry;
    }

    public async Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(bool refreshSources,
        CancellationToken cancellationToken = default) =>
        (await GetInventoryAsync(refreshSources, cancellationToken).ConfigureAwait(false)).Apps;

    public async Task<SoftwareInventorySnapshot> GetInventoryAsync(bool refreshSources,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_resolveWinget() is null)
            return await _readRegistry(cancellationToken).ConfigureAwait(false);
        try
        {
            return await _winget.GetInventoryAsync(refreshSources, cancellationToken).ConfigureAwait(false);
        }
        // A verified missing executable/alias at launch is different from a
        // source, network, access-denied, cancellation or installer failure.
        catch (WingetExecutableUnavailableException)
        {
            return await _readRegistry(cancellationToken).ConfigureAwait(false);
        }
    }

    public Task<SoftwareUpdateResult> UpdateAsync(InstalledApp app, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        cancellationToken.ThrowIfCancellationRequested();
        // Do not route inventory rows to WinGet even if it was restored later.
        if (app.InventoryOnly || app.Id.StartsWith("arp:", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(new SoftwareUpdateResult(false, "Registry inventory only; update availability is unknown.", -1));
        if (_resolveWinget() is null)
            return Task.FromResult(new SoftwareUpdateResult(false, "WinGet is unavailable. Restore App Installer or use the publisher's official updater.", -1));
        return _winget.UpdateAsync(app, cancellationToken);
    }
}
