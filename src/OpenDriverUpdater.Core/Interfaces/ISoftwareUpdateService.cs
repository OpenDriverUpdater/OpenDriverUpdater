using OpenDriverUpdater.Core.Models;

namespace OpenDriverUpdater.Core.Interfaces;

/// <summary>
/// Lists installed applications and updates them where the selected provider supports updates.
/// </summary>
public interface ISoftwareUpdateService
{
    /// <summary>
    /// Lists installed applications, including any newer version available.
    /// </summary>
    /// <param name="refreshSources">Refresh the package sources first so "available" versions are current.</param>
    Task<IReadOnlyList<InstalledApp>> GetInstalledAppsAsync(
        bool refreshSources,
        CancellationToken cancellationToken = default);

    /// <summary>Lists applications with the provider capability for this particular result.
    /// The default preserves the historically WinGet-only interface contract for existing implementations.
    /// </summary>
    async Task<SoftwareInventorySnapshot> GetInventoryAsync(
        bool refreshSources,
        CancellationToken cancellationToken = default) =>
        new(await GetInstalledAppsAsync(refreshSources, cancellationToken).ConfigureAwait(false), SoftwareInventoryBackend.Winget);

    /// <summary>Updates one application to its latest available version.</summary>
    Task<SoftwareUpdateResult> UpdateAsync(
        InstalledApp app,
        CancellationToken cancellationToken = default);
}
