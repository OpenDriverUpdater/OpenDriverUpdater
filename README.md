# OpenDriverUpdater

<p align="center">
  <img src="img/banner_odu.jpg" alt="OpenDriverUpdater banner" width="800" />
</p>

<p align="center">
  <strong>Safe. Open. Transparent.</strong><br />
  The Driver Updater Windows Actually Needs.
</p>

<p align="center">
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/actions/workflows/build.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/OpenDriverUpdater/OpenDriverUpdater/build.yml?branch=main&label=Build%20%26%20Test&style=for-the-badge" alt="Build and test status" />
  </a>
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/releases">
    <img src="https://img.shields.io/github/v/release/OpenDriverUpdater/OpenDriverUpdater?display_name=tag&style=for-the-badge" alt="Latest release" />
  </a>
  <a href="LICENSE">
    <img src="https://img.shields.io/github/license/OpenDriverUpdater/OpenDriverUpdater?style=for-the-badge" alt="MIT License" />
  </a>
  <a href="https://dotnet.microsoft.com/">
    <img src="https://img.shields.io/badge/.NET-11.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 11" />
  </a>
  <a href="https://learn.microsoft.com/en-us/windows/apps/winui/">
    <img src="https://img.shields.io/badge/WinUI-3-0078D4?style=for-the-badge&logo=windows&logoColor=white" alt="WinUI 3" />
  </a>
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater">
    <img src="https://img.shields.io/badge/GitHub-OpenDriverUpdater-blue?logo=github" alt="OpenDriverUpdater on GitHub" />
  </a>
  <a href="https://odu.crty-dev.com/">
    <img src="https://img.shields.io/badge/Website-odu.crty--dev.com-green?logo=google-chrome" alt="OpenDriverUpdater website" />
  </a>
  <a href="https://www.virustotal.com/gui/file/384b1532ef8f9f2368ad1e5ac63a0dc11fd2da8e9b53b479c159eced5cb9f79f/detection">
    <img src="https://img.shields.io/badge/VirusTotal-View%20file%20scan-darkgreen?logo=virustotal" alt="VirusTotal scan for a specific file hash" />
  </a>
</p>

<p align="center">
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/stargazers">
    <img src="https://img.shields.io/github/stars/OpenDriverUpdater/OpenDriverUpdater?style=flat-square&logo=github" alt="GitHub stars" />
  </a>
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/network/members">
    <img src="https://img.shields.io/github/forks/OpenDriverUpdater/OpenDriverUpdater?style=flat-square&logo=github" alt="GitHub forks" />
  </a>
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/graphs/contributors">
    <img src="https://img.shields.io/github/contributors/OpenDriverUpdater/OpenDriverUpdater?style=flat-square" alt="Contributors" />
  </a>
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/issues">
    <img src="https://img.shields.io/github/issues/OpenDriverUpdater/OpenDriverUpdater?style=flat-square" alt="Open issues" />
  </a>
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/commits/main">
    <img src="https://img.shields.io/github/last-commit/OpenDriverUpdater/OpenDriverUpdater/main?style=flat-square" alt="Last commit" />
  </a>
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/releases">
    <img src="https://img.shields.io/github/downloads/OpenDriverUpdater/OpenDriverUpdater/total?style=flat-square" alt="Release downloads" />
  </a>
</p>

---

## 📸 Preview

<p align="center">
  <img src="Web/public/img/desktop-devices.png" alt="OpenDriverUpdater application preview" width="850" />
</p>

<p align="center"><em>A modern WinUI 3 dashboard and command-line interface for Windows driver management.</em></p>

## ✨ About

**OpenDriverUpdater** is a free and open-source Windows driver management project built around safety, transparency, and user control.

It helps users identify their hardware, find relevant driver updates from trusted sources, verify downloaded packages, and manage installations using native Windows tools.

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 11](https://img.shields.io/badge/.NET-11.0-purple.svg)](https://dotnet.microsoft.com/)
[![WinUI 3](https://img.shields.io/badge/WinUI-3-0078D4.svg)](https://learn.microsoft.com/en-us/windows/apps/winui/)
[![GitHub](https://img.shields.io/badge/GitHub-OpenDriverUpdater-blue?logo=github)](https://github.com/OpenDriverUpdater/OpenDriverUpdater)
[![Website](https://img.shields.io/badge/Website-odu.crty-dev.com-green?logo=google-chrome)](https://odu.crty-dev.com/)
[![VirusTotal](https://img.shields.io/badge/VirusTotal-View%20file%20scan-darkgreen?logo=virustotal)](https://www.virustotal.com/gui/file/384b1532ef8f9f2368ad1e5ac63a0dc11fd2da8e9b53b479c159eced5cb9f79f/detection)

Our goal is to provide a lightweight, privacy-respecting alternative to commercial driver updater utilities.

### Our principles

- **Safety first** — prioritize trusted sources, signature validation, and file integrity.
- **Transparency** — make driver information and installation actions understandable.
- **User control** — users decide what to download and install.
- **Privacy** — no advertisements, tracking, or bundled software.
- **Open source** — MIT-licensed development with community contributions.

## 🚀 Features

| Feature | Description |
| --- | --- |
| 🔍 **Hardware detection** | Detects devices using Windows Management Instrumentation (WMI) and Plug and Play APIs. |
| 🧠 **Smart driver matching** | Matches driver candidates using hardware IDs and device information. |
| 🛡️ **Trust and safety checks** | Evaluates driver candidates and validates supported digital signatures. |
| 🌐 **Trusted sources** | Integrates with Microsoft Update Catalog and official Intel, AMD, and NVIDIA sources. |
| 🔐 **Download verification** | Supports secure downloads and SHA-256 integrity verification. |
| 📦 **Driver installation** | Uses Windows `pnputil` for native driver package installation. |
| 🖥️ **Desktop application** | Native WinUI 3 interface with a modern dark theme. |
| 🧰 **Command-line interface** | CLI commands for scanning, checking, downloading, installing, and exporting results. |
| 🧾 **Local history** | SQLite-backed storage for supported scan history and update records. |
| 🚫 **No bloat** | No ads, tracking, or bundled third-party applications. |

## 📊 Live project activity

The badges and contributor panel below are generated from public GitHub repository data. They refresh automatically as GitHub updates repository activity. Third-party image services may cache results briefly.

<p align="center">
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/graphs/contributors">
    <img src="https://contrib.rocks/image?repo=OpenDriverUpdater/OpenDriverUpdater" alt="OpenDriverUpdater contributors" />
  </a>
</p>

<p align="center">
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/graphs/contributors">View contributor graph</a>
  ·
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/graphs/commit-activity">View commit activity</a>
  ·
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/pulse">View repository pulse</a>
</p>

<p align="center">
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater">
    <img src="https://github-readme-stats.vercel.app/api/pin/?username=OpenDriverUpdater&repo=OpenDriverUpdater&show_owner=true&hide_border=true" alt="OpenDriverUpdater repository statistics" />
  </a>
</p>

> These visualizations are external, automatically refreshed summaries. GitHub remains the source of truth for stars, forks, contributors, releases, and commit history.

## 🧱 Architecture

The solution is organized into independent layers to keep business logic, platform services, user interfaces, and tests maintainable.

```text
OpenDriverUpdater.sln
├── src/
│   ├── OpenDriverUpdater.Core           # Business logic, models, interfaces, and rules
│   ├── OpenDriverUpdater.Infrastructure # Windows APIs, networking, storage, and security
│   ├── OpenDriverUpdater.App            # WinUI 3 desktop application (MVVM)
│   └── OpenDriverUpdater.Cli            # Command-line interface
└── tests/
    ├── OpenDriverUpdater.Core.Tests
    └── OpenDriverUpdater.Infrastructure.Tests
```

| Layer | Responsibility | Dependencies |
| --- | --- | --- |
| **Core** | Business logic, models, interfaces, and rules | None |
| **Infrastructure** | Windows APIs, networking, storage, and security services | Core |
| **App** | Native WinUI 3 desktop interface using MVVM | Core, Infrastructure |
| **CLI** | Command-line tools and automation | Core, Infrastructure |
| **Tests** | Automated tests for core and infrastructure components | Relevant project layers |

## ⚙️ Requirements

- Windows 10 or Windows 11 for the desktop driver-management application.
- .NET 11 SDK.
- Visual Studio 2026 (18.12 or later) with the **Windows application development** workload for the WinUI 3 app.
- Administrator privileges may be required for certain device and driver operations.

The portable CLI and selected non-UI components target .NET 11 on Linux and macOS. CI coverage and release artifacts are not the same as native updater support; see the [platform verification matrix](docs/PLATFORM-VERIFICATION.md). Windows driver-management commands require the Windows-target CLI running on Windows.

## 🚀 Build and run

Clone the repository:

```powershell
git clone https://github.com/OpenDriverUpdater/OpenDriverUpdater.git
cd OpenDriverUpdater
```

On Windows, build the full solution and run tests:

```powershell
dotnet restore OpenDriverUpdater.sln
dotnet build OpenDriverUpdater.sln -c Release
dotnet test OpenDriverUpdater.sln -c Release
```

On Linux/macOS, use the portable-only build and test script instead of the WinUI solution: `bash scripts/verify-portable-cli.sh`.

Run the CLI with the target appropriate to the operating system (Windows hardware scan, or portable native-discovery capability display):

```powershell
# Windows (full hardware scanning via WMI)
dotnet run --project src/OpenDriverUpdater.Cli -f net11.0-windows -- scan

# Linux/macOS: read-only capability listing (no native commands)
dotnet run --project src/OpenDriverUpdater.Cli -f net11.0 -p:TargetFrameworks=net11.0 -- discover-updates --providers
```

> [!IMPORTANT]
> **Building the WinUI 3 desktop application:** use Visual Studio 2026 (18.12 or later) with the Windows application development workload and Windows App SDK installed. The standard .NET CLI may not build the WinUI project on a machine without the required Windows development components.

## 🛠️ CLI commands

| Command | Description |
| --- | --- |
| `scan` | Windows-target only: scan connected devices via WMI. |
| `list-devices` | Windows-target only: list detected hardware and device details. |
| `check-updates` | Windows-target only: search for available driver updates. |
| `discover-updates` | Read-only native update discovery on supported platforms; see [support matrix](docs/NATIVE-UPDATE-DISCOVERY.md). |
| `download <id>` | Windows-target only: download a selected driver package. |
| `install <path>` | Windows-target only: install a driver package using `pnputil`. |
| `export-json` | Windows-target only: export scan results to JSON. |

Run `--help` with the CLI to inspect the options available in your current build.

### Experimental read-only native discovery

The new CLI command does not change drivers, install packages, explicitly refresh Linux package caches, require winget, or invoke elevation. On Linux, existing PackageKit is preferred when its backend advertises update discovery; configured backends may still contact metadata sources, with the distro-native read-only fallback used only when the common provider is unavailable or unsupported. On macOS, Apple Software Update remains the native discovery path; the capability-only display can detect standard Homebrew paths but never executes Homebrew, which may bootstrap dependencies even for a query. It uses the current platform's own tool and explicitly identifies the kind of result. This is a first cross-platform discovery step, not a cross-platform installer.

```sh
dotnet run --project src/OpenDriverUpdater.Cli -f net11.0 -p:TargetFrameworks=net11.0 -- discover-updates --providers
dotnet run --project src/OpenDriverUpdater.Cli -f net11.0 -p:TargetFrameworks=net11.0 -- discover-updates
# Optional Linux firmware metadata query:
dotnet run --project src/OpenDriverUpdater.Cli -f net11.0 -p:TargetFrameworks=net11.0 -- discover-updates --firmware
```

See [native discovery safety, sources and supported families](docs/NATIVE-UPDATE-DISCOVERY.md). Existing Windows driver installers remain unchanged. The Windows Software page keeps WinGet primary, with an [inventory-only fallback when WinGet is absent](docs/WINDOWS-SOFTWARE-INVENTORY.md). Cached results may be stale, incomplete or unavailable.

## 🔄 Continuous integration

GitHub Actions runs the repository's **Cross-Platform Build & Test** workflow:

- **Windows:** retains solution build/test (including WinGet tests), Windows application and installer artifact steps, and adds a capability-only CLI smoke check.
- **Linux x64:** builds/tests the portable CLI, boots the exact self-contained glibc release executable in isolation, and uploads it with native libraries bundled.
- **macOS 15 Apple Silicon:** a standard public-repository CI job is configured to build/test the portable CLI and check capability-only startup; a green macOS run is required to establish runtime evidence. No macOS release artifact or native update query.
- **Pull requests and pushes to `main`:** trigger automated checks. The existing tagged release job packages Windows and Linux x64 artifacts only; macOS checks do not change the release asset list.

See [platform verification, limitations and reproducible capability startup measurements](docs/PLATFORM-VERIFICATION.md). Published releases are available on the [Releases page](https://github.com/OpenDriverUpdater/OpenDriverUpdater/releases).

[![Build and test workflow](https://img.shields.io/github/actions/workflow/status/OpenDriverUpdater/OpenDriverUpdater/build.yml?branch=main&label=Build%20%26%20Test&style=flat-square)](https://github.com/OpenDriverUpdater/OpenDriverUpdater/actions/workflows/build.yml)

## 🗺️ Roadmap

The roadmap reflects the project's current development plan. Items may be refined as security reviews, testing, and community feedback progress.

### Phase 1 — Foundation ✅

- [x] Device scanning through WMI and Plug and Play APIs.
- [x] Hardware ID extraction and matching.
- [x] Microsoft Update Catalog integration.
- [x] Initial WinUI 3 desktop application and CLI.

### Phase 2 — Intelligence and utility ✅

- [x] Reduce noise from generic Microsoft and ACPI devices.
- [x] Group duplicate and related device entries.
- [x] Improve device-class categorization.
- [x] Prioritize important device categories such as GPU, Wi-Fi, audio, and storage.
- [x] Add secure streaming downloads and SHA-256 verification.

### Phase 3 — Installation and safety ✅

- [x] Authenticode signature-validation engine.
- [x] Driver installation through native `pnputil`.
- [x] System safety and recovery-related functionality.
- [x] Additional vendor driver-source integrations.
- [x] SQLite-based local history and update records.

### Ongoing work

- [ ] Continue improving hardware and driver matching accuracy.
- [ ] Expand automated tests and security review coverage.
- [ ] Improve documentation and troubleshooting guidance.
- [ ] Make the contribution process easier for new developers.
- [ ] Prepare signed, verifiable release distribution.

## 🤝 Contributing

Contributions are welcome — bug reports, documentation improvements, testing, and code contributions all help the project.

1. Read [CONTRIBUTING.md](CONTRIBUTING.md).
2. Check existing [issues](https://github.com/OpenDriverUpdater/OpenDriverUpdater/issues) or open a new one.
3. Fork the repository and create a focused branch.
4. Make your changes and run the relevant build and tests.
5. Submit a pull request with a clear description of the change.

<p align="center">
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/graphs/contributors">
    <img src="https://img.shields.io/github/contributors/OpenDriverUpdater/OpenDriverUpdater?label=Project%20contributors&style=for-the-badge" alt="Project contributors" />
  </a>
  <a href="https://github.com/OpenDriverUpdater/OpenDriverUpdater/pulls">
    <img src="https://img.shields.io/badge/Contributions-Pull%20Requests-2ea44f?style=for-the-badge&logo=github" alt="Submit a pull request" />
  </a>
</p>

Please also review our [Code of Conduct](CODE_OF_CONDUCT.md) and [Security Policy](SECURITY.md).

## 🔐 Security

If you discover a security vulnerability, please do not disclose it in a public issue. Follow the responsible disclosure instructions in [SECURITY.md](SECURITY.md).

## 🌐 Community discussion and references

- **PC Web Plus community discussion:** [OpenDriverUpdater discussion on the PC Web Plus forum](https://www.pcwebplus.nl/phpbb/viewtopic.php?t=24789) — a public forum thread from 6–8 May 2026 with questions and replies from forum participants.
- **Project website:** [odu.crty-dev.com](https://odu.crty-dev.com/)
- **Source code and releases:** [GitHub repository](https://github.com/OpenDriverUpdater/OpenDriverUpdater) · [Releases](https://github.com/OpenDriverUpdater/OpenDriverUpdater/releases)

The forum link is provided as a record of community discussion. It should not be interpreted as an endorsement, certification, or independent security audit.

## Code signing policy

OpenDriverUpdater plans to use free code signing from [SignPath.io](https://signpath.io/) with a certificate from the SignPath Foundation, subject to approval. This policy does not indicate that a specific release is signed.

- Committers and reviewers: [contributors](https://github.com/OpenDriverUpdater/OpenDriverUpdater/graphs/contributors)
- Approver: [@CRTYPUBG](https://github.com/CRTYPUBG)
- [Privacy policy](https://odu.crty-dev.com/privacy)

## 📜 License

OpenDriverUpdater is released under the [MIT License](LICENSE).

Copyright © OpenDriverUpdater Contributors.

## 🔗 Links

- **Website:** https://odu.crty-dev.com
- **GitHub organization:** https://github.com/OpenDriverUpdater
- **Source code:** https://github.com/OpenDriverUpdater/OpenDriverUpdater
- **Issues and bug reports:** https://github.com/OpenDriverUpdater/OpenDriverUpdater/issues
- **Releases:** https://github.com/OpenDriverUpdater/OpenDriverUpdater/releases

---

<p align="center">
  <strong>Safe. Open. Transparent.</strong><br />
  Built for Windows users. Improved by the open-source community.
</p>
