namespace OpenDriverUpdater.Core.Models;

public enum SoftwareInventoryBackend { Winget, WindowsRegistry }

/// <summary>A list and its capability belong to the same query, even when the list is empty.</summary>
public sealed record SoftwareInventorySnapshot
{
    public SoftwareInventorySnapshot(IReadOnlyList<InstalledApp> Apps,
        SoftwareInventoryBackend Backend, bool IsPartial = false)
    {
        ArgumentNullException.ThrowIfNull(Apps);
        var rows = Apps.ToArray();
        if (Backend == SoftwareInventoryBackend.WindowsRegistry &&
            rows.Any(app => app is null || !app.InventoryOnly))
            throw new ArgumentException("Windows registry inventory must contain only inventory-only rows.", nameof(Apps));

        // Keep the validated membership stable: callers cannot insert an
        // upgradeable app into a registry snapshot after construction.
        this.Apps = Array.AsReadOnly(rows);
        this.Backend = Backend;
        this.IsPartial = IsPartial;
    }

    public IReadOnlyList<InstalledApp> Apps { get; }
    public SoftwareInventoryBackend Backend { get; }
    public bool IsPartial { get; }

    public void Deconstruct(out IReadOnlyList<InstalledApp> Apps,
        out SoftwareInventoryBackend Backend, out bool IsPartial)
        => (Apps, Backend, IsPartial) = (this.Apps, this.Backend, this.IsPartial);

    public bool IsInventoryOnly => Backend == SoftwareInventoryBackend.WindowsRegistry;

    public string InventoryOnlyMessage =>
        $"Windows registry inventory: {Apps.Count} listed program{(Apps.Count == 1 ? "" : "s")}. " +
        (IsPartial ? "Inventory may be incomplete. " : "") +
        "WinGet is unavailable. Update availability is unknown; no updates can be installed from this inventory. " +
        "Portable and Store apps may not be listed. Restore App Installer or use the publisher's official updater.";
}
