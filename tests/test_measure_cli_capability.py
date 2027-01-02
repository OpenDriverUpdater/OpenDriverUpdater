"""Synthetic capability CLI fixtures; never runs native tools or real ODU."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


SCRIPT = Path(__file__).resolve().parents[1] / "scripts" / "measure-cli-capability.py"


@unittest.skipUnless(sys.platform in ("linux", "darwin"), "POSIX wait4 required")
class MeasureCapabilityTests(unittest.TestCase):
    def fixture(self, path, expected_prefix):
        expected = "[SystemPackage]" if sys.platform == "linux" else "[AppleSystem]"
        path.write_text(
            "#!" + sys.executable + "\n"
            "import sys\n"
            "assert sys.argv[1:] == " + repr(expected_prefix + ["discover-updates", "--providers"]) + "\n"
            "print(" + repr(expected) + ")\n"
        )
        path.chmod(0o700)

    def unexpected_execution_fixture(self, path, marker):
        path.write_text(
            "#!" + sys.executable + "\n"
            "from pathlib import Path\n"
            "Path(" + repr(str(marker)) + ").touch()\n"
            "print('[SystemPackage] [AppleSystem]')\n"
        )
        path.chmod(0o700)

    def run_measure(self, odu, *args, cwd=None):
        return subprocess.run([sys.executable, str(SCRIPT), str(odu), "--runs", "3", *args],
                              cwd=cwd, text=True, capture_output=True, timeout=30, check=False)

    def test_standalone_metacharacters_are_literal_path(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            build = root / "build ; touch unexpected"
            build.mkdir()
            path = build / "odu"
            self.fixture(path, [])
            result = self.run_measure(path, cwd=root)
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(len(json.loads(result.stdout)["samples"]), 3)
            self.assertFalse((root / "unexpected").exists())

    def test_dotnet_and_dll_path_are_separate_literal_arguments(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            build = root / "build $(touch unexpected)"
            host = root / "sdk ; touch unexpected"
            build.mkdir()
            host.mkdir()
            path = build / "odu.dll"
            path.touch()
            dotnet = host / "dotnet"
            self.fixture(dotnet, ["exec", "./odu.dll"])
            marker = root / "unexpected-host"
            self.unexpected_execution_fixture(build / "dotnet", marker)
            result = self.run_measure(path, "--dotnet", str(dotnet), cwd=root)
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(json.loads(result.stdout)["mode"], "framework-dependent")
            self.assertFalse((root / "unexpected").exists())
            self.assertFalse(marker.exists())

    def test_directory_rejected_before_process_execution(self):
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp) / "odu"
            directory.mkdir()
            result = self.run_measure(directory)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("must be a regular file", result.stderr)
            self.assertNotIn("Traceback", result.stderr)

    def test_arbitrary_executable_name_rejected(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "unrelated"
            marker = Path(tmp) / "executed"
            self.unexpected_execution_fixture(path, marker)
            result = self.run_measure(path)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("must be named odu", result.stderr)
            self.assertFalse(marker.exists())

    def test_arbitrary_dotnet_name_rejected(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            path = root / "odu.dll"
            path.touch()
            host = root / "unrelated"
            marker = root / "executed"
            self.unexpected_execution_fixture(host, marker)
            result = self.run_measure(path, "--dotnet", str(host))
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("must be named dotnet", result.stderr)
            self.assertFalse(marker.exists())

    def test_dotnet_inside_artifact_directory_rejected(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            path = root / "odu.dll"
            path.touch()
            host = root / "dotnet"
            marker = root / "executed"
            self.unexpected_execution_fixture(host, marker)
            result = self.run_measure(path, "--dotnet", str(host))
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("outside the artifact directory", result.stderr)
            self.assertFalse(marker.exists())

    def test_dotnet_path_separator_cannot_add_search_directory(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            build = root / "build"
            build.mkdir()
            path = build / "odu.dll"
            path.touch()
            host_dir = root / ("sdk" + os.pathsep + "injected")
            host_dir.mkdir()
            host = host_dir / "dotnet"
            marker = root / "executed"
            self.unexpected_execution_fixture(host, marker)
            result = self.run_measure(path, "--dotnet", str(host))
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("PATH separator", result.stderr)
            self.assertFalse(marker.exists())

    def test_nonexecutable_rejected_before_process_execution(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "odu"
            path.touch()
            result = self.run_measure(path)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("must be executable", result.stderr)
            self.assertNotIn("Traceback", result.stderr)


if __name__ == "__main__":
    unittest.main()
