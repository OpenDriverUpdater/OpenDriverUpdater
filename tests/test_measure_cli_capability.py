"""Synthetic capability CLI fixtures; never runs native tools or real ODU."""
import json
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

    def run_measure(self, odu, *args, cwd=None):
        return subprocess.run([sys.executable, str(SCRIPT), str(odu), "--runs", "3", *args],
                              cwd=cwd, text=True, capture_output=True, timeout=30, check=False)

    def test_standalone_metacharacters_are_literal_path(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            path = root / "odu ; touch unexpected"
            self.fixture(path, [])
            result = self.run_measure(path, cwd=root)
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(len(json.loads(result.stdout)["samples"]), 3)
            self.assertFalse((root / "unexpected").exists())

    def test_dotnet_and_dll_path_are_separate_literal_arguments(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            path = root / "odu $(touch unexpected).dll"
            path.touch()
            dotnet = root / "dotnet ; touch unexpected"
            self.fixture(dotnet, [str(path)])
            result = self.run_measure(path, "--dotnet", str(dotnet), cwd=root)
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(json.loads(result.stdout)["mode"], "framework-dependent")
            self.assertFalse((root / "unexpected").exists())

    def test_directory_rejected_before_process_execution(self):
        with tempfile.TemporaryDirectory() as tmp:
            result = self.run_measure(tmp)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("must be a regular file", result.stderr)
            self.assertNotIn("Traceback", result.stderr)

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
