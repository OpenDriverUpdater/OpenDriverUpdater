# Experimental native update discovery

`odu discover-updates` selects only the present operating system's native discovery provider. The platform-neutral Core interface has no installation/download/elevation operations. The Infrastructure layer selects a fixed absolute executable and arguments; the CLI prints its category, result status, caveat and bounded local report. It does not add dependencies, background services, shell pipelines, registry changes, drivers, or package installation. Existing Windows hardware scanning, pnputil installation and winget application updates are unchanged.

| Platform / family | Native discovery method | Result meaning |
|---|---|---|
| Windows | Windows Update Agent cached Driver-type search using an isolated non-interactive Windows PowerShell process | Driver-class candidates from existing Windows Update policy/cache. Some firmware may be classified as drivers. Not package-install approval or a replacement for winget's app catalog. |
| macOS | Apple `softwareupdate --list` | Apple system/software update listing; may contact Apple for metadata, not install or download update payloads. Firmware may be part of macOS updates. |
| Debian/Ubuntu derivatives | `apt-get --simulate --no-download upgrade` | Simulated package update plan using currently available metadata. |
| Fedora/RHEL derivatives | DNF5 `--cacheonly check-upgrade` if installed, otherwise DNF `--cacheonly check-update` | Package update listing; exit code 100 indicates updates, not failure. |
| SUSE/openSUSE | `zypper --non-interactive --no-refresh list-updates` | Package updates from current repository metadata. |
| Arch/Manjaro | `pacman -Qu` | Upgrade listing from local synchronization databases. |
| Alpine | `apk --no-network version -l '<'` | Package version comparison using cached metadata. |
| Linux (opt-in firmware) | `fwupdmgr --json --no-metadata-check --no-unreported-check --no-reboot-check --no-remote-check get-updates` | Firmware metadata releases already known by configured fwupd (usually LVFS). Only device name and release version shown; no raw device IDs/serials printed. Unsupported tool versions or malformed results reported rather than automatically refreshing. |
| Other Linux families (NixOS, Gentoo, Void, Slackware, etc.), unidentified Linux or other OS | No automatic guess | Unavailable; further family-specific work needed. |

Linux package reports are **not** driver recommendations: kernel modules, OS libraries, firmware packages and application packages can come from the same package manager. Existing configured repositories can include third-party sources; no claim that every listed repository is an official distribution repository or every candidate is verified for hardware. Native package-manager cache freshness and completeness vary, particularly on minimal or immutable systems. No cache refresh is initiated by this command. Native tools may maintain their own local logs/caches; “read-only” here means no update installation, payload downloading, privilege escalation or device changes are requested.

The Windows provider queries WUA with `Online=false` and `CanAutomaticallyUpgradeService=false`; it performs no download/install/EULA acceptance. It is a winget-free **driver discovery path**, not a measured lower-RAM benchmark and not a replacement for Windows app updates. No new global dependency, and only one native command at a time. Native stdout/stderr retained at most 65,536 characters apiece; oversized results and failures do not report up-to-date status; control characters are removed from displayed native text. Timeout 45 seconds covers native execution and pipe draining, with cancellation and closed stdin. If a parent exits while a descendant holds a redirected pipe, the caller still stops waiting; owned process-tree termination is best effort.

## Command use

- `discover-updates --providers`: capability/selection only (checks executable file presence, not service readiness), no native processes.
- `discover-updates`: native report for this OS.
- `discover-updates --firmware`: additionally query Linux fwupd if installed. Optional, no refresh.
- For a discovery query (not capability-only listing), exit 0 means the selected native query completed (not proof the system is current). Exit 1 means one or more selected providers were unavailable, failed, or returned partial output. Existing platform tools may have limited or missing metadata.

## Verification expectations

Provider-selection and response handling tests use synthetic outputs via the process-runner interface; they never execute update commands. A Linux-only synthetic shell/sleep fixture verifies the pipe-draining timeout; it does not inspect or change system updates. Local capability display is safe to smoke-test. A maintainer should validate Windows WUA, macOS Software Update, each distro family/version and the optional fwupd JSON schema on disposable supported systems before declaring full runtime support; no new installation functionality is in scope. Actual vendor driver eligibility, OS package signatures, firmware compatibility, user approval and rollback require platform-specific policy and tests, not one universal driver kernel.

## Primary documentation

- [Microsoft WUA search criteria](https://learn.microsoft.com/en-us/windows/win32/api/wuapi/nf-wuapi-iupdatesearcher-search), [searcher properties](https://learn.microsoft.com/en-us/windows/win32/wua_sdk/iupdatesearcher-properties), [Online property](https://learn.microsoft.com/en-us/windows/desktop/api/wuapi/nf-wuapi-iupdatesearcher-get_online).
- [Apple Software Update](https://support.apple.com/en-us/108382), [Mac firmware updates via Software Update](https://support.apple.com/en-euro/guide/mac-help/mchlp2609/27/mac/27); consult the installed macOS `man softwareupdate` for the platform's command options.
- [Debian apt-get manual](https://manpages.debian.org/trixie/apt/apt-get.8.en.html), [DNF documentation](https://dnf.readthedocs.io/en/latest/command_ref.html), [DNF5 check-upgrade](https://dnf5.readthedocs.io/en/stable/commands/check-upgrade.8.html), [DNF5 cache options](https://dnf5.readthedocs.io/en/stable/dnf5.8.html).
- [openSUSE zypper manual](https://manpages.opensuse.org/Tumbleweed/zypper/zypper.8.en.html), [Arch pacman manual](https://man.archlinux.org/man/pacman.8), [Alpine apk-tools manual](https://github.com/alpinelinux/apk-tools/blob/master/doc/apk.8.scd), [apk version manual](https://github.com/alpinelinux/apk-tools/blob/master/doc/apk-version.8.scd).
- [fwupdmgr documentation](https://fwupd.github.io/libfwupdplugin/fwupdmgr.html) and [fwupd project](https://github.com/fwupd/fwupd), [native client metadata-check and result implementation](https://github.com/fwupd/fwupd/blob/main/src/fu-cli.c).
