#!/usr/bin/env bash
# Linux/macOS build and non-mutating CLI smoke. No native update query is run.
set -euo pipefail
cd "$(dirname "$0")/.."

if [[ "$#" -gt 1 || ("$#" -eq 1 && "$1" != "--smoke-only") ]]; then
  echo "Usage: $0 [--smoke-only]" >&2
  exit 2
fi
if [[ "$#" -eq 0 ]]; then
  dotnet build src/OpenDriverUpdater.Cli/OpenDriverUpdater.Cli.csproj -c Release -f net11.0 -p:TargetFrameworks=net11.0
  dotnet test tests/OpenDriverUpdater.Core.Tests/OpenDriverUpdater.Core.Tests.csproj -c Release \
    --settings tests/OpenDriverUpdater.Discovery.Tests/NativeDiscovery.runsettings --verbosity normal
  dotnet test tests/OpenDriverUpdater.Discovery.Tests/OpenDriverUpdater.Discovery.Tests.csproj -c Release \
    -p:TargetFramework=net11.0 -p:TargetFrameworks=net11.0 \
    --settings tests/OpenDriverUpdater.Discovery.Tests/NativeDiscovery.runsettings --verbosity normal
fi

# The built portable runtime must not advertise Windows-only operations. Check
# before the negative command test, so broken registration does not run a scan.
cli=src/OpenDriverUpdater.Cli/bin/Release/net11.0/odu.dll
help="$(dotnet "$cli" --help)"
printf '%s\n' "$help"
grep -q 'discover-updates' <<<"$help"
if grep -Eq '^[[:space:]]*(scan|list-devices|check-updates|download|install|export-json)([[:space:]]|$)' <<<"$help"; then
  echo "Portable CLI advertised a Windows-only command" >&2
  exit 1
fi
if dotnet "$cli" scan; then
  echo "Unsupported portable scan unexpectedly succeeded" >&2
  exit 1
fi

# Capability-only mode is executable-presence inspection, not a real update lookup.
capabilities="$(dotnet "$cli" discover-updates --providers)"
printf '%s\n' "$capabilities"
case "$(uname -s)" in
  Linux)
    grep -Fq '[SystemPackage]' <<<"$capabilities"
    if grep -Fq 'Homebrew [managed software; presence only]' <<<"$capabilities"; then
      echo "macOS-only capability leaked into Linux" >&2
      exit 1
    fi
    ;;
  Darwin)
    grep -Fq 'Apple Software Update [AppleSystem]' <<<"$capabilities"
    grep -Fq 'Homebrew [managed software; presence only]' <<<"$capabilities"
    grep -Fq 'No brew command was run' <<<"$capabilities"
    ;;
  *) echo "Unsupported portable smoke-test host" >&2; exit 1 ;;
esac
