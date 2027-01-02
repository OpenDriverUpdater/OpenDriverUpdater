#!/usr/bin/env python3
"""Measure only the no-native-command capability listing of a built ODU CLI."""
import argparse
import json
import os
import platform
import signal
from pathlib import Path
import statistics
import subprocess
import sys
import tempfile
import time


def measure(artifact_dir, framework_dependent, env):
    # wait4 reports the child process's max RSS. Separate samples avoid
    # resource.getrusage(RUSAGE_CHILDREN)'s cumulative maximum.
    with tempfile.TemporaryFile() as output, tempfile.TemporaryFile() as error:
        start = time.perf_counter_ns()
        # Only fixed capability commands are supported. The caller selects a
        # trusted build directory, not an executable name or command argument.
        # For the framework-dependent mode PATH contains the validated SDK's
        # absolute directory, never the artifact directory or relative entries.
        if framework_dependent:
            process = subprocess.Popen(
                ["dotnet", "exec", "./odu.dll", "discover-updates", "--providers"],
                cwd=artifact_dir, shell=False, stdin=subprocess.DEVNULL,
                stdout=output, stderr=error, env=env)
        else:
            process = subprocess.Popen(
                ["./odu", "discover-updates", "--providers"],
                cwd=artifact_dir, shell=False, stdin=subprocess.DEVNULL,
                stdout=output, stderr=error, env=env)
        # Blocking wait4 is normally immediate (capability only); bound an
        # unexpected hang without a shell or native update command.
        while True:
            pid, status, usage = os.wait4(process.pid, os.WNOHANG)
            if pid:
                break
            if time.perf_counter_ns() - start > 15_000_000_000:
                try:
                    os.kill(process.pid, signal.SIGKILL)
                except ProcessLookupError:
                    pass
                _, status, _ = os.wait4(process.pid, 0)
                process.returncode = os.waitstatus_to_exitcode(status)
                raise RuntimeError("Capability command exceeded 15 seconds")
            time.sleep(0.002)
        elapsed_ms = (time.perf_counter_ns() - start) / 1_000_000
        process.returncode = os.waitstatus_to_exitcode(status)
        output.seek(0)
        text = output.read(65_537)
        expected = b"[SystemPackage]" if sys.platform == "linux" else b"[AppleSystem]"
        if process.returncode != 0 or len(text) > 65_536 or expected not in text:
            raise RuntimeError(f"Capability command failed or returned unexpected output (exit {process.returncode})")
        # Linux ru_maxrss is KiB; Darwin uses bytes.
        rss_kib = usage.ru_maxrss / (1024 if sys.platform == "darwin" else 1)
        return {"wall_ms": round(elapsed_ms, 2), "max_rss_kib": round(rss_kib)}


def trusted_local_file(parser, path, label, expected_name, executable=False):
    # This only validates file shape/permissions, not provenance. The caller
    # is responsible for trusting the locally selected binary or assembly.
    try:
        if path.name != expected_name:
            parser.error(f"{label} must be named {expected_name}")
        resolved = path.resolve(strict=True)
        if resolved.name != expected_name:
            parser.error(f"{label} must resolve to {expected_name}")
        if not resolved.is_file():
            parser.error(f"{label} must be a regular file")
        if executable and not os.access(resolved, os.X_OK):
            parser.error(f"{label} must be executable")
    except (OSError, RuntimeError) as error:
        parser.error(f"{label} could not be resolved: {error}")
    return resolved


def main():
    if sys.platform not in ("linux", "darwin"):
        raise SystemExit("This measurement script supports Linux and macOS only")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("odu", type=Path, help="Path to the trusted local build artifact named odu or odu.dll")
    parser.add_argument("--runs", type=int, default=10, choices=range(3, 31), metavar="3-30")
    parser.add_argument("--dotnet", type=Path, help="Trusted local SDK host named dotnet for a framework-dependent DLL")
    args = parser.parse_args()
    framework_dependent = args.dotnet is not None
    odu = trusted_local_file(parser, args.odu, "odu",
                             "odu.dll" if framework_dependent else "odu",
                             executable=not framework_dependent)
    dotnet = None
    if framework_dependent:
        dotnet = trusted_local_file(parser, args.dotnet, "dotnet", "dotnet",
                                    executable=True)
        if dotnet.parent == odu.parent:
            parser.error("dotnet host must be outside the artifact directory")
        if os.pathsep in str(dotnet.parent):
            parser.error("dotnet host directory must not contain the PATH separator")
    # A fresh private bundle extraction directory makes the first sample
    # cold with respect to extraction; subsequent samples reuse it. No
    # writes to the invoking user's default .NET extraction cache.
    with tempfile.TemporaryDirectory(prefix="odu-measure-") as bundle_dir:
        env = dict(os.environ, DOTNET_BUNDLE_EXTRACT_BASE_DIR=bundle_dir)
        if dotnet is not None:
            env["PATH"] = str(dotnet.parent)
        samples = [measure(odu.parent, framework_dependent, env)
                   for _ in range(args.runs)]
    print(json.dumps({
        "host_os": platform.system(),
        "architecture": platform.machine(),
        "mode": "framework-dependent" if args.dotnet else "standalone",
        "operation": "discover-updates --providers",
        "samples": samples,
        "first_sample_wall_ms": samples[0]["wall_ms"],
        "median_wall_ms": round(statistics.median(s["wall_ms"] for s in samples), 2),
        "median_max_rss_kib": round(statistics.median(s["max_rss_kib"] for s in samples)),
        "largest_max_rss_kib": max(s["max_rss_kib"] for s in samples),
        "limitations": "Local process startup/exit and max RSS only; first sample has a fresh bundle extraction directory, subsequent samples reuse it; OS/file cache state varies. Not a WinGet, GUI, native update or whole-system RAM benchmark."
    }, indent=2))


if __name__ == "__main__":
    main()
