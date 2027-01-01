namespace OpenDriverUpdater.Infrastructure.Discovery;

internal enum DiscoveryOs { Windows, MacOS, Linux, Other }
internal enum LinuxFamily { Debian, Fedora, Suse, Arch, Alpine, Unknown }

internal sealed record NativeDiscoveryPlatform(DiscoveryOs OS, LinuxFamily Family, string SystemDirectory)
{
    public static NativeDiscoveryPlatform Current()
    {
        if (OperatingSystem.IsWindows())
            return new(DiscoveryOs.Windows, LinuxFamily.Unknown, Environment.SystemDirectory);
        if (OperatingSystem.IsMacOS())
            return new(DiscoveryOs.MacOS, LinuxFamily.Unknown, "");
        if (!OperatingSystem.IsLinux())
            return new(DiscoveryOs.Other, LinuxFamily.Unknown, "");

        // os-release is data, never source or execute it.
        foreach (var path in new[] { "/etc/os-release", "/usr/lib/os-release" })
        {
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length <= 65536)
                    return new(DiscoveryOs.Linux, ReadFamily(File.ReadAllText(path)), "");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return new(DiscoveryOs.Linux, LinuxFamily.Unknown, "");
    }

    internal static LinuxFamily ReadFamily(string data)
    {
        string? id = null, likes = null;
        foreach (var line in data.Split('\n'))
        {
            var separator = line.IndexOf('=');
            if (separator < 0) continue;
            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim().Trim('\"', '\'');
            if (key == "ID") id = value;
            if (key == "ID_LIKE") likes = value;
        }
        var exact = MapFamily(id);
        if (exact != LinuxFamily.Unknown) return exact;
        var candidates = (likes ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(MapFamily).Where(f => f != LinuxFamily.Unknown).Distinct().ToArray();
        return candidates.Length == 1 ? candidates[0] : LinuxFamily.Unknown;
    }

    private static LinuxFamily MapFamily(string? id) => id?.ToLowerInvariant() switch
    {
        "debian" or "ubuntu" or "linuxmint" or "pop" or "kali" or "raspbian" or "devuan" => LinuxFamily.Debian,
        "fedora" or "rhel" or "centos" or "rocky" or "almalinux" or "ol" or "nobara" => LinuxFamily.Fedora,
        "suse" or "opensuse" or "opensuse-leap" or "opensuse-tumbleweed" or "sles" => LinuxFamily.Suse,
        "arch" or "archlinux" or "manjaro" or "endeavouros" => LinuxFamily.Arch,
        "alpine" => LinuxFamily.Alpine,
        _ => LinuxFamily.Unknown
    };
}
