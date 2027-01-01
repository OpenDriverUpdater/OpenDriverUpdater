# Windows software inventory fallback

The Windows Software page continues to use its existing WinGet list/upgrade service when WinGet is available. It does not choose a backend based on RAM or replace WinGet's update catalog. When the executable is absent (or a launch reports a missing file/path), the page instead lists registered Add/Remove Programs entries, using read-only HKLM/HKCU 32-bit and 64-bit registry views where applicable. The fallback requires no new package manager, elevation, external download, WMI Win32_Product query, registry modification, uninstall-string execution, or icon extraction.

A registry record is inventory only: display name/version, opaque local record identity (shown as Registry entry, not a package ID), no verified update source, no available-version claim. Identical shared-view records can be deduplicated; separate keys or scopes are not merged based on name/publisher. The application explicitly shows update availability as unknown and does not enable Update or Update All. Even if WinGet is restored later, a previously issued inventory row cannot be used as a WinGet package identity; refresh first. Empty or incomplete inventory does not prove the machine is current. Portable and Store apps may not appear. A normal WinGet source/network/access failure remains visible as a failure rather than silently switching provider.

If WinGet is not available, restore App Installer through Microsoft-supported steps or use the publisher's official updater. The application will not install Chocolatey, Scoop, WinGet, or other managers automatically, nor guess a registry record's package identity in a third-party catalog. Separate managed-only alternatives and Mac/Linux workflows require their own capability/ownership contracts.

Primary documentation:
- [Microsoft WinGet list](https://learn.microsoft.com/en-us/windows/package-manager/winget/list)
- [Microsoft WinGet availability](https://learn.microsoft.com/en-us/windows/package-manager/winget/)
- [Windows Installer Uninstall registry values](https://learn.microsoft.com/en-us/windows/win32/msi/uninstall-registry-key)
- [Microsoft inventory guidance and Win32_Product repair warning](https://learn.microsoft.com/en-us/powershell/scripting/samples/working-with-software-installations)
