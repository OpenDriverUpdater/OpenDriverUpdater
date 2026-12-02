#if WINDOWS
using System.Management;
#endif
using System.Linq;
using System.Text.RegularExpressions;
using OpenDriverUpdater.Core.Enums;
using OpenDriverUpdater.Core.Interfaces;
using OpenDriverUpdater.Core.Models;

namespace OpenDriverUpdater.Infrastructure.Hardware;

/// <summary>
/// WMI tabanlı donanım tarayıcısı — Win32_PnPSignedDriver ve Win32_PnPEntity sorgularını birleştirir.
/// </summary>
public sealed class WmiHardwareScanner : IHardwareScanner
{
    private readonly ILoggerService _logger;

    public WmiHardwareScanner(ILoggerService logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<IReadOnlyList<DeviceInfo>> ScanAsync(CancellationToken cancellationToken = default)
    {
        var devices = new List<DeviceInfo>();

#if WINDOWS
        try
        {
            var pnpIdMap = LoadPnpEntityIds(cancellationToken);

            using var searcher = new ManagementObjectSearcher(
                "SELECT * FROM Win32_PnPSignedDriver WHERE DeviceName IS NOT NULL");

            foreach (var obj in searcher.Get())
            {
                cancellationToken.ThrowIfCancellationRequested();

                var deviceId = obj["DeviceID"]?.ToString();
                var deviceName = obj["DeviceName"]?.ToString();

                if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(deviceName))
                    continue;

                var (hardwareIds, compatibleIds) = ResolveIdsForDevice(deviceId, pnpIdMap);

                var device = new DeviceInfo
                {
                    Id = deviceId,
                    Name = deviceName,
                    Class = ParseDeviceClass(obj["DeviceClass"]?.ToString()),
                    Manufacturer = obj["Manufacturer"]?.ToString(),
                    HardwareIds = hardwareIds,
                    CompatibleIds = compatibleIds,
                    InstalledDriverVersion = obj["DriverVersion"]?.ToString(),
                    InstalledDriverDate = ParseDriverDate(obj["DriverDate"]?.ToString()),
                    InstalledProvider = obj["DriverProviderName"]?.ToString()
                };

                devices.Add(device);
            }

            // Phase 2: Noise reduction, improved classification, smart grouping
            var filtered = FilterNoise(devices);
            var classified = ImproveClassification(filtered);
            var grouped = GroupDuplicates(classified);

            _logger.Info("WMI scan completed: {Raw} devices found, {Filtered} after processing", devices.Count, grouped.Count);

            devices.Clear();
            devices.AddRange(grouped);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Error("WMI scan failed", ex);
        }
#else
        _logger.Warn("WmiHardwareScanner is not supported on this platform.");
#endif

        return Task.FromResult<IReadOnlyList<DeviceInfo>>(devices);
    }

#if WINDOWS
    private Dictionary<string, (IReadOnlyList<string> HardwareIds, IReadOnlyList<string> CompatibleIds)> LoadPnpEntityIds(
        CancellationToken cancellationToken)
    {
        var map = new Dictionary<string, (IReadOnlyList<string>, IReadOnlyList<string>)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID, HardwareID, CompatibleID FROM Win32_PnPEntity WHERE DeviceID IS NOT NULL");

            foreach (var obj in searcher.Get())
            {
                cancellationToken.ThrowIfCancellationRequested();

                var id = obj["DeviceID"]?.ToString();
                if (string.IsNullOrWhiteSpace(id))
                    continue;

                var hw = ExtractStringArray(obj["HardwareID"]);
                var compat = ExtractStringArray(obj["CompatibleID"]);
                map[id] = (hw, compat);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Warn("Win32_PnPEntity query failed, falling back to DeviceID parsing: {Error}", ex.Message);
        }

        return map;
    }

    private static IReadOnlyList<string> ExtractStringArray(object? raw)
    {
        if (raw is not string[] arr || arr.Length == 0)
            return [];

        return arr
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
#endif

    internal static (IReadOnlyList<string> HardwareIds, IReadOnlyList<string> CompatibleIds) ResolveIdsForDevice(
        string deviceId,
        IReadOnlyDictionary<string, (IReadOnlyList<string> HardwareIds, IReadOnlyList<string> CompatibleIds)>? pnpIdMap)
    {
        if (pnpIdMap is not null && pnpIdMap.TryGetValue(deviceId, out var entry) && entry.HardwareIds.Count > 0)
        {
            var merged = new List<string>(entry.HardwareIds);

            // Include device-specific compatible IDs (e.g. PCI\VEN_xxxx&DEV_yyyy or USB\VID_xxxx&PID_yyyy)
            // so exact matching against Microsoft Catalog queries works without enabling generic class IDs.
            foreach (var cid in entry.CompatibleIds)
            {
                if (IsDeviceSpecificId(cid) && !merged.Contains(cid, StringComparer.OrdinalIgnoreCase))
                    merged.Add(cid);
            }

            return (merged, entry.CompatibleIds);
        }

        return (ExtractFallbackHardwareIds(deviceId), []);
    }

    internal static IReadOnlyList<string> ExtractFallbackHardwareIds(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return [];

        var list = new List<string>();
        void Add(string s)
        {
            if (!string.IsNullOrWhiteSpace(s) && !list.Contains(s, StringComparer.OrdinalIgnoreCase))
                list.Add(s);
        }

        // Strip trailing PnP instance segment (e.g. PCI\VEN_...&DEV_...\3&11583659&0&A0 -> PCI\VEN_...&DEV_...)
        var firstSlash = deviceId.IndexOf('\\');
        var lastSlash = deviceId.LastIndexOf('\\');
        var baseId = (firstSlash > 0 && lastSlash > firstSlash)
            ? deviceId[..lastSlash]
            : deviceId;

        Add(baseId);

        var revIdx = baseId.IndexOf("&REV_", StringComparison.OrdinalIgnoreCase);
        if (revIdx > 0) Add(baseId[..revIdx]);

        var miIdx = baseId.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase);
        if (miIdx > 0) Add(baseId[..miIdx]);

        var subsysIdx = baseId.IndexOf("&SUBSYS_", StringComparison.OrdinalIgnoreCase);
        if (subsysIdx > 0) Add(baseId[..subsysIdx]);

        return list;
    }

    private static bool IsDeviceSpecificId(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Contains("&CC_", StringComparison.OrdinalIgnoreCase))
            return false;

        return (id.Contains("VEN_", StringComparison.OrdinalIgnoreCase) && id.Contains("DEV_", StringComparison.OrdinalIgnoreCase))
            || (id.Contains("VID_", StringComparison.OrdinalIgnoreCase) && id.Contains("PID_", StringComparison.OrdinalIgnoreCase));
    }

    private static DeviceClass ParseDeviceClass(string? className) => className?.ToUpperInvariant() switch
    {
        "DISPLAY" or "MONITOR" => DeviceClass.Display,
        "NET" => DeviceClass.Network,
        "MEDIA" or "AUDIOENDPOINT" => DeviceClass.Audio,
        "USB" => DeviceClass.USB,
        "BLUETOOTH" => DeviceClass.Bluetooth,
        "DISKDRIVE" or "HDDCONTROLLER" or "SCSIADAPTER" or "HDC" or "STORAGE" => DeviceClass.Storage,
        "KEYBOARD" or "MOUSE" or "HIDCLASS" or "HID" => DeviceClass.Input,
        "PRINTER" => DeviceClass.Printer,
        "CAMERA" or "IMAGE" => DeviceClass.Camera,
        "BIOMETRIC" => DeviceClass.Biometric,
        "FIRMWARE" => DeviceClass.Firmware,
        "SYSTEM" or "SECURITYDEVICES" => DeviceClass.System,
        _ => DeviceClass.Unknown,
    };

    private static DateTime? ParseDriverDate(string? dateStr)
    {
        if (string.IsNullOrWhiteSpace(dateStr)) return null;

        // WMI tarih formatı: yyyyMMddHHmmss.ffffff+zzz
        var clean = dateStr.Split('.')[0];
        return DateTime.TryParseExact(clean, "yyyyMMddHHmmss",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var result) ? result : null;
    }

    private static List<DeviceInfo> FilterNoise(IReadOnlyList<DeviceInfo> devices)
    {
        var noiseKeywords = new[] { "acpi", "root", "swd", "bthle", "standard", "basic", "generic", "enumerator", "composite" };
        var filtered = new List<DeviceInfo>();

        foreach (var d in devices)
        {
            var name = d.Name ?? "";
            var manufacturer = d.Manufacturer ?? "";

            // Filter ACPI / system spam by Device ID prefix
            if (d.Id.StartsWith("ACPI\\", StringComparison.OrdinalIgnoreCase) ||
                d.Id.StartsWith("ROOT\\", StringComparison.OrdinalIgnoreCase) ||
                d.Id.StartsWith("SWD\\", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Filter Microsoft generic devices
            var isMicrosoftGeneric = manufacturer.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) &&
                                     noiseKeywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase));
            if (isMicrosoftGeneric)
                continue;

            // Filter devices with empty name or manufacturer = "Generic"
            if (manufacturer.Equals("Generic", StringComparison.OrdinalIgnoreCase) && noiseKeywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase)))
                continue;

            filtered.Add(d);
        }

        return filtered;
    }

    private static List<DeviceInfo> ImproveClassification(IReadOnlyList<DeviceInfo> devices)
    {
        foreach (var d in devices)
        {
            if (d.Class != DeviceClass.Unknown)
                continue;

            var name = d.Name ?? "";
            var hw = string.Join("|", d.HardwareIds);

            // Heuristic classification from name / hardware id (avoid matching vendor names like "amd"/"nvidia" alone as Display)
            if (name.Contains("graphics", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("radeon", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("geforce", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("rtx ", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("gtx ", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("quadro", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("display", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("vga", StringComparison.OrdinalIgnoreCase) ||
                hw.Contains("&CC_03", StringComparison.OrdinalIgnoreCase))
            {
                d.Class = DeviceClass.Display;
            }
            else if (name.Contains("wireless", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("wi-fi", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("wifi", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("ethernet", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("network adapter", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("gbe", StringComparison.OrdinalIgnoreCase) ||
                     hw.Contains("VEN_14E4", StringComparison.OrdinalIgnoreCase) ||
                     hw.Contains("NET\\"))
            {
                d.Class = DeviceClass.Network;
            }
            else if (name.Contains("audio", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("sound", StringComparison.OrdinalIgnoreCase) ||
                     hw.Contains("HDAUDIO\\"))
            {
                d.Class = DeviceClass.Audio;
            }
            else if (name.Contains("disk", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("storage", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("sata", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("nvme", StringComparison.OrdinalIgnoreCase) ||
                     hw.Contains("SCSI\\") ||
                     hw.Contains("DISKDRIVE"))
            {
                d.Class = DeviceClass.Storage;
            }
            else if (name.Contains("psp ", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("smbus", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("pci express", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("pci standard", StringComparison.OrdinalIgnoreCase) ||
                     name.Contains("chipset", StringComparison.OrdinalIgnoreCase))
            {
                d.Class = DeviceClass.System;
            }
            else if (name.Contains("usb", StringComparison.OrdinalIgnoreCase) ||
                     hw.Contains("USB\\VID_"))
            {
                d.Class = DeviceClass.USB;
            }
        }

        return devices.ToList();
    }

    private static List<DeviceInfo> GroupDuplicates(IReadOnlyList<DeviceInfo> devices)
    {
        var map = new Dictionary<string, DeviceInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (var d in devices)
        {
            var manufacturer = d.Manufacturer ?? "";
            var name = NormalizeDeviceName(d.Name);

            var key = $"{manufacturer}||{name}";

            if (map.TryGetValue(key, out var existing))
            {
                // Keep the entry with newer driver version or more info
                if (CompareVersions(d.InstalledDriverVersion, existing.InstalledDriverVersion) > 0)
                {
                    map[key] = d;
                }
            }
            else
            {
                map[key] = d;
            }
        }

        return map.Values.ToList();
    }

    private static string NormalizeDeviceName(string name)
    {
        var trimmed = name.Trim();
        trimmed = Regex.Replace(trimmed, @"\s*\(\d+\)$", "");
        trimmed = Regex.Replace(trimmed, @"\s*#\d+$", "");
        return trimmed;
    }

    private static int CompareVersions(string? v1, string? v2)
    {
        if (string.IsNullOrWhiteSpace(v1) && string.IsNullOrWhiteSpace(v2)) return 0;
        if (string.IsNullOrWhiteSpace(v1)) return -1;
        if (string.IsNullOrWhiteSpace(v2)) return 1;

        if (Version.TryParse(v1.TrimStart('v', 'V').Trim(), out var parsed1) &&
            Version.TryParse(v2.TrimStart('v', 'V').Trim(), out var parsed2))
        {
            return parsed1.CompareTo(parsed2);
        }

        return string.Compare(v1, v2, StringComparison.OrdinalIgnoreCase);
    }
}
