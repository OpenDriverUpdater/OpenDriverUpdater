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


def measure(command, env):
    # wait4 reports the child process's max RSS. Separate samples avoid
    # resource.getrusage(RUSAGE_CHILDREN)'s cumulative maximum.
    with tempfile.TemporaryFile() as output, tempfile.TemporaryFile() as error:
        start = time.perf_counter_ns()
        process = subprocess.Popen(command, stdin=subprocess.DEVNULL,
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


def main():
    if sys.platform not in ("linux", "darwin"):
        raise SystemExit("This measurement script supports Linux and macOS only")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("odu", type=Path, help="Path to a trusted, locally built standalone odu")
    parser.add_argument("--runs", type=int, default=10, choices=range(3, 31), metavar="3-30")
    parser.add_argument("--dotnet", type=Path, help="Optional dotnet executable if odu is a framework-dependent DLL")
    args = parser.parse_args()
    executable = args.odu.resolve(strict=True)
    command = [str(executable)]
    if args.dotnet:
        command.insert(0, str(args.dotnet.resolve(strict=True)))
    command += ["discover-updates", "--providers"]
    # A fresh private bundle extraction directory makes the first sample
    # cold with respect to extraction; subsequent samples reuse it. No
    # writes to the invoking user's default .NET extraction cache.
    with tempfile.TemporaryDirectory(prefix="odu-measure-") as bundle_dir:
        env = dict(os.environ, DOTNET_BUNDLE_EXTRACT_BASE_DIR=bundle_dir)
        samples = [measure(command, env) for _ in range(args.runs)]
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
