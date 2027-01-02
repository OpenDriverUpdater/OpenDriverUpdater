# Platform support and verification

**A provider implementation, a synthetic test, a CLI build, a capability-only boot, and a real native update query on hardware are different evidence.** OpenDriverUpdater does not implement a universal cross-platform kernel-driver installer. The native discovery command lists the operating system/provider's available update information; it never requests package installation, privileged operation, or driver changes. Native metadata/cache/network behavior depends on the provider.

| Platform / artifact | Implemented functionality | Build/test and boot scope | Not established |
|---|---|---|---|
| Windows 10/11 desktop, Windows-target CLI | Existing WMI scan, matching, Windows driver download/installation, WinGet-managed software; registry inventory-only fallback when WinGet is missing; cached WUA read-only discovery | Existing Windows solution build/test/installer workflow retained, with Windows CLI help and capability-only check; simulated WinGet/registry/WUA tests | Full real native update/runtime coverage and comparative RAM savings; Chocolatey/Scoop automatic update discovery |
| Portable CLI (`net11.0`) | Native read-only discovery; Windows-target-only driver commands are not registered | Core and native discovery synthetic tests on supported CI hosts | No WMI/pnputil scanner/installer or Wine-equivalent access; no app installation |
| Linux x64 (glibc) | Optional PackageKit + distro-specific APT/DNF/DNF5/Zypper/Pacman fallback; optional fwupd report | Framework-dependent build/boot; self-contained `linux-x64` single-file artifact with native libraries and isolated capability-only boot | Live backend updates on every family, device-specific driver matching; no guarantee of strict offline metadata |
| Alpine / Linux musl x64 | APK discovery adapter logic, optional compatible PackageKit | Synthetic adapter tests only; no verified musl boot/artifact | Do not use glibc Linux release as an Alpine/musl support claim |
| Linux arm64 and other architectures | Platform/family provider code; no architecture-specific support guarantee | No verified Linux ARM release artifact or native runtime coverage | Separate RID build and actual compatible-host boot required before distribution claims |
| macOS 15 Apple Silicon | Apple Software Update listing; Homebrew standard-path presence only | Standard public CI job configured for framework-dependent CLI build/tests/capability-only boot (actual green run required); Apple/Homebrew behavior synthetic-tested | Real Apple native query, Homebrew update status, separate driver matching, App Store inventory or macOS release artifact |
| Intel macOS | Apple-oriented provider code and standard Homebrew path presence model | Synthetic tests only; no Intel runner or artifact verified for this change | Actual Intel runtime compatibility/boot/release |
| Other families / OS | Existing PackageKit only on Linux if its current backend advertises the role; otherwise explicit unsupported/unavailable | Synthetic unknown-family cases | No guessed package manager or universal driver support |

The Linux release asset remains `odu-<tag>-linux-x64.tar.gz`; it is a **glibc x64** executable. The macOS CI check does not upload or alter release assets. Framework-dependent portable CLI use requires a compatible .NET 11 runtime/SDK and system prerequisites. Microsoft documents Alpine and architecture-specific requirements separately; a RID-targeted compile is insufficient without actually booting the artifact in the intended environment.

## Reproduce the safe checks

On Linux or macOS, with .NET 11 SDK already available:

```sh
bash scripts/verify-portable-cli.sh
```

This builds/tests the portable projects (not the WinUI solution), checks that Windows-only commands are absent from portable CLI help, checks that the unsupported command is rejected by the parser, and runs **only** capability listing. Mocked provider tests do not execute real package managers, Apple softwareupdate, WUA, or Homebrew. After an independent equivalent build, the capability/help checks alone can be run with `bash scripts/verify-portable-cli.sh --smoke-only`.

For the Linux x64 standalone release artifact (run on a compatible glibc x64 host):

```sh
dotnet publish src/OpenDriverUpdater.Cli/OpenDriverUpdater.Cli.csproj -c Release -f net11.0 -p:TargetFrameworks=net11.0 -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ./publish/linux-cli
bash scripts/verify-linux-cli-artifact.sh ./publish/linux-cli/odu
```

The artifact check copies only the executable to a temporary directory, boots it with `discover-updates --providers`, and checks that its native SQLite library was embedded/extracted. No database is opened or written. This specifically detects the previous packaging gap where the native SQLite library was placed beside the executable but omitted from the uploaded artifact.

## Reproducible local capability measurement

On Linux or macOS, with Python 3 and a trusted locally built CLI:

```sh
python3 scripts/measure-cli-capability.py ./publish/linux-cli/odu --runs 10
# Or framework-dependent build, supplying an existing dotnet executable:
python3 scripts/measure-cli-capability.py ./src/OpenDriverUpdater.Cli/bin/Release/net11.0/odu.dll --dotnet "$(command -v dotnet)" --runs 10
```

Only `discover-updates --providers` is executed using fixed argument lists. The local build artifact must be named `odu` (standalone) or `odu.dll` (framework-dependent); the latter uses a trusted SDK host named `dotnet` outside the artifact directory. The measurement script does not accept an arbitrary executable name or extra command arguments. Use only trusted local build outputs and SDK installations. This measures wall time from process spawn to exit, and per-process maximum resident set size (RSS) via wait4; Linux reports KiB, macOS values are normalized to KiB. A fresh temporary bundle extraction directory is used for the first run and reused for subsequent samples; OS cache state may vary. This is not a GUI, WinGet, package update latency, real hardware or whole-system memory benchmark. Do not extrapolate results to other machines or claim a RAM reduction without a controlled comparison.

Example measured locally on Debian 13 x86_64 using .NET SDK 11.0.100 and the corrected self-contained glibc executable (2027-01-01, 10 runs): median capability startup/exit **165.23 ms**, median max RSS **25,392 KiB (~24.80 MiB)**, largest observed max RSS **25,524 KiB (~24.93 MiB)**; first sample with fresh bundle extraction **429.17 ms**. This is a limited local observation, not a memory guarantee or a comparison with WinGet. Actual artifact was 81,044,461 bytes before compression, including its runtime/native dependencies.

## CI/resource policy and primary sources

- Public standard GitHub-hosted runner usage is documented as free, including `macos-15` arm64. The added macOS job is bounded to 15 minutes and disabled for private repositories; existing Windows/Linux and release flows are preserved. No larger/paid runner added.
- [GitHub standard hosted runners](https://docs.github.com/en/actions/reference/runners/github-hosted-runners), [.NET macOS supported versions](https://learn.microsoft.com/en-us/dotnet/core/install/macos), [.NET Alpine prerequisites](https://learn.microsoft.com/dotnet/core/install/linux-alpine), [.NET single-file native-library bundling](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview).
- See [native discovery](NATIVE-UPDATE-DISCOVERY.md) for supported providers/safety caveats and [Windows software inventory](WINDOWS-SOFTWARE-INVENTORY.md) for the WinGet fallback's intentionally limited coverage.
