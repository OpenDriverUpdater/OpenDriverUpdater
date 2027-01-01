namespace OpenDriverUpdater.Core.Models;

/// <summary>
/// An application reported by WinGet or a read-only Windows program inventory.
/// </summary>
public sealed class InstalledApp
{
    public string Name { get; set; } = string.Empty;

    /// <summary>winget package ID, or an ARP/MSIX identifier for apps winget can't match to a source.</summary>
    public string Id { get; set; } = string.Empty;

    public string? InstalledVersion { get; set; }

    /// <summary>Newer version available from <see cref="Source"/>; empty when none.</summary>
    public string? AvailableVersion { get; set; }

    /// <summary>winget source (e.g. "winget", "msstore"). Empty when winget can't track this app.</summary>
    public string? Source { get; set; }

    /// <summary>Associated app icon path when the operating system exposes one.</summary>
    public string? LogoPath { get; set; }

    /// <summary>Inventory-only entries have no verified update source and cannot be upgraded.</summary>
    public bool InventoryOnly { get; init; }

    /// <summary>winget knows where this app comes from, so it can tell whether it's up to date.</summary>
    public bool IsTracked => !InventoryOnly && !string.IsNullOrWhiteSpace(Source);

    public bool HasUpdate => !InventoryOnly && !string.IsNullOrWhiteSpace(AvailableVersion);

    /// <summary>winget shortened the ID to fit its table (ends with an ellipsis).</summary>
    public bool IsIdTruncated => WingetTextUtil.IsTruncated(Id);

    public override string ToString() =>
        $"{Name} [{Id}] {InstalledVersion}{(HasUpdate ? $" -> {AvailableVersion}" : "")}";
}
