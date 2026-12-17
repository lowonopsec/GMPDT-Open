#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Build the real starter with source, bundled, and explicit SDK references."""

from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
PROJECT = "PaintClone.Example.csproj"
SDK = "PaintClone.PluginSdk.dll"


class StarterSdkTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.scratch = tempfile.TemporaryDirectory(prefix="gmpdt-starter-sdk-")
        cls.addClassCleanup(cls.scratch.cleanup)
        cls.root = Path(cls.scratch.name)
        shutil.copyfile(ROOT / "global.json", cls.root / "global.json")
        for directory in ("PluginSdk", "PluginStarter"):
            shutil.copytree(ROOT / directory, cls.root / directory,
                            ignore=shutil.ignore_patterns("bin", "obj", ".plugins"))
        cls.sdk_project = cls.root / "PluginSdk" / "PaintClone.PluginSdk.csproj"
        built = cls.dotnet("build", str(cls.sdk_project), "-c", "Release")
        if built.returncode != 0:
            raise RuntimeError(built.stdout)
        cls.sdk = cls.root / "PluginSdk" / "bin" / "Release" / "net8.0" / SDK

    @classmethod
    def dotnet(cls, *args):
        return subprocess.run(
            ["dotnet", *args, "-p:UseSharedCompilation=false", "-p:NuGetAudit=false", "-m:1", "-nr:false"],
            cwd=cls.root, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding="utf-8",
            timeout=120, text=True, check=False,
        )

    def publish(self, project, *args):
        output = self.root / "compiled" / self._testMethodName
        result = self.dotnet("publish", str(project / PROJECT), "-c", "Release",
                             "--self-contained", "false", "-o", str(output), *args)
        return result, output

    def detached(self):
        starter = self.root / "Detached projects" / self._testMethodName
        shutil.copytree(ROOT / "PluginStarter", starter, ignore=shutil.ignore_patterns("bin", "obj", ".plugins"))
        return starter

    def assert_package(self, result, output):
        self.assertEqual(0, result.returncode, result.stdout)
        for filename in ("plugin.json", "PaintClone.Example.dll", "PaintClone.Example.deps.json"):
            self.assertTrue((output / filename).is_file(), filename)
        self.assertFalse((output / SDK).exists(), "The package must use the editor's SDK at runtime.")

    def assert_bad_sdk(self, result):
        self.assertNotEqual(0, result.returncode, result.stdout)
        self.assertIn("GMPDTSDK001", result.stdout)
        self.assertNotIn("error CS0246", result.stdout)

    def test_builds_with_sdk_source_project(self):
        self.assert_package(*self.publish(self.root / "PluginStarter"))

    def test_builds_with_adjacent_legacy_sdk_assembly(self):
        starter = self.detached()
        shutil.copyfile(self.sdk, starter / SDK)
        self.assert_package(*self.publish(starter))

    def test_builds_with_explicit_sdk_assembly_in_path_with_spaces(self):
        starter = self.detached()
        sdk_folder = self.root / "Example editor for SDK test"
        sdk_folder.mkdir()
        sdk = sdk_folder / SDK
        shutil.copyfile(self.sdk, sdk)
        self.assert_package(*self.publish(starter, f"-p:PaintCloneSdk={sdk}"))

    def test_missing_detached_reference_names_the_sdk_and_its_option(self):
        result, _ = self.publish(self.detached())
        self.assert_bad_sdk(result)
        self.assertIn(f"{SDK} was not found", result.stdout)
        self.assertIn("-p:PaintCloneSdk", result.stdout)

    def test_missing_explicit_reference_does_not_fall_back_to_sdk_source(self):
        missing = self.root / "path typo" / SDK
        result, _ = self.publish(self.root / "PluginStarter", f"-p:PaintCloneSdk={missing}")
        self.assert_bad_sdk(result)
        self.assertIn("PaintCloneSdk was set to", result.stdout)
        self.assertIn(str(missing), result.stdout)


if __name__ == "__main__":
    unittest.main()
