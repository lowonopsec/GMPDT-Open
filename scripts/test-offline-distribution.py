#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Small offline tests; no real downloads, system runtime changes or visible GUI required."""
import base64
import hashlib
import io
import os
from pathlib import Path
import runpy
import re
import shutil
import subprocess
import sys
import tempfile
import time
import unittest

sys.dont_write_bytecode = True
P = runpy.run_path(str(Path(__file__).with_name("package-offline.py")))
BOOT = P["BOOT"]
from smoke_linux_app_menu import smoke_linux_app_menu


class OfflineDistributionTests(unittest.TestCase):
    def test_runtime_source_is_a_stable_specific_microsoft_asset(self):
        digest = hashlib.sha512(b"official").hexdigest()
        files = [{"name": "dotnet-runtime-" + rid + ext, "rid": rid,
                  "url": "https://builds.dotnet.microsoft.com/dotnet/test" + ext, "hash": digest}
                 for rid, ext in P["RIDS"].items()]
        data = {"channel-version": "10.0", "latest-runtime": "10.0.16",
                "releases": [{"runtime": {"version": "10.0.16", "files": files}}]}
        for f in files:
            self.assertEqual(("10.0.16", f["url"], digest), P["select_runtime"](data, f["rid"]))
        with self.assertRaises(ValueError):
            P["select_runtime"](data, "win-x64", "10.0.14")
        with self.assertRaises(ValueError):
            P["safe_url"]("https://example.org/runtime.zip")

    def test_verified_download_keeps_existing_file_and_removes_bad_partial(self):
        with tempfile.TemporaryDirectory() as scratch:
            path = Path(scratch) / "runtime.zip"
            with self.assertRaises(ValueError):
                P["checked_download"](io.BytesIO(b"damaged"), path, hashlib.sha512(b"correct").hexdigest())
            self.assertFalse(path.exists())
            expected = b"verified"
            P["checked_download"](io.BytesIO(expected), path, hashlib.sha512(expected).hexdigest())
            with self.assertRaises(FileExistsError):
                P["checked_download"](io.BytesIO(b"other"), path, "")
            self.assertEqual(expected, path.read_bytes())

    def test_windows_installer_registers_exact_built_in_documents_without_setting_defaults(self):
        source = (BOOT.parents[1] / "src/Gmpdt.Core/DocumentIo.cs").read_text(encoding="utf-8")
        portable = source.split("#if PORTABLE_AVALONIA_CODECS", 1)[1].split("#else", 1)[0]
        patterns = re.search(r'OpenPatterns = "([^"]+)"', portable).group(1)
        supported = {pattern[1:] for pattern in patterns.split(";")} | {".gmp16"}
        associations = (BOOT / "WindowsImageAssociations.iss").read_text(encoding="utf-8")
        open_with = re.findall(r'Software\\Classes\\(\.[a-z0-9]+)\\OpenWithProgids"', associations)
        capabilities = re.findall(r'\\FileAssociations"; ValueType: string; ValueName: "(\.[a-z0-9]+)"', associations)
        self.assertCountEqual(supported, open_with)
        self.assertCountEqual(supported, capabilities)
        self.assertNotIn("UserChoice", associations)
        self.assertEqual(len(supported), associations.count("Flags: uninsdeletevalue"))
        setup = (BOOT / "OfflineSetup.iss").read_text(encoding="utf-8")
        self.assertIn("ChangesAssociations=yes", setup)
        self.assertIn('#include "WindowsImageAssociations.iss"', setup)
        self.assertIn('Flags: shellexec nowait postinstall skipifsilent unchecked', setup)
        self.assertIn('registeredAppUser=GMPDT-{#Edition}', setup)

    @unittest.skipUnless(sys.platform.startswith("linux") and os.geteuid() != 0, "Linux user menu")
    def test_linux_menu_registers_both_layouts_and_removes_only_the_shortcut(self):
        script = Path(__file__).with_name("GMPDT-linux-menu.sh").resolve()
        with tempfile.TemporaryDirectory(prefix="gmpdt app menu ") as scratch:
            root = Path(scratch)
            data = root / "data"
            env = {**os.environ, "XDG_DATA_HOME": str(data)}
            entry = data / "applications/io.github.lowonopsec.GMPDT.desktop"
            icon = data / "icons/hicolor/64x64/apps/io.github.lowonopsec.GMPDT.png"
            for layout in ("portable", "bundled"):
                app = root / (layout + " GMPDT")
                app.mkdir()
                dll_dir = app if layout == "portable" else app / "app"
                dll_dir.mkdir(exist_ok=True)
                dll = dll_dir / "GMPDT.Linux.dll"
                dll.touch()
                launch = app / "GMPDT"
                launch.write_text("#!/bin/sh\nexit 0\n", encoding="utf-8")
                launch.chmod(0o755)
                subprocess.run(["bash", script], cwd=app, env=env, check=True, capture_output=True)
                self.assertIn(f'Exec="{launch.resolve()}"', entry.read_text(encoding="utf-8"))
                self.assertEqual(b"\x89PNG\r\n\x1a\n", icon.read_bytes()[:8])
                desktop_file_validate = shutil.which("desktop-file-validate")
                if desktop_file_validate:
                    subprocess.run([desktop_file_validate, entry], check=True)
                rejected = subprocess.run(["bash", script, root], env=env, capture_output=True)
                self.assertNotEqual(rejected.returncode, 0)
                self.assertIn(f'Exec="{launch.resolve()}"', entry.read_text(encoding="utf-8"))
                subprocess.run(["bash", script, "--uninstall"], env=env, check=True, capture_output=True)
                self.assertFalse(entry.exists())
                self.assertFalse(icon.exists())
                self.assertTrue(launch.exists())
                self.assertTrue(dll.exists())
                packaged_script = app / script.name
                with self.assertRaisesRegex(RuntimeError, "missing its app-menu installer"):
                    smoke_linux_app_menu(app)
                shutil.copyfile(script, packaged_script)
                smoke_linux_app_menu(app)

    def test_actual_outer_launcher_forwards_arguments_and_private_runtime(self):
        with tempfile.TemporaryDirectory(prefix="gmpdt offline launcher ") as scratch:
            root = Path(scratch)
            runtime = root / "runtime"
            app = root / "app"
            runtime.mkdir()
            app.mkdir()
            capture = root / "captured.txt"
            windows = os.name == "nt"
            if windows:
                csc = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
                wrapper = root / "GMPDT.exe"
                src = root / "launcher.cs"
                shutil.copyfile(BOOT / "OfflineLauncher.cs.in", src)
                subprocess.run([csc, "/nologo", "/target:winexe", "/platform:x64", "/r:System.Windows.Forms.dll",
                                "/out:" + str(wrapper), src], check=True)
                # Child writes the arguments actually received, not the string assembled by the launcher.
                child = root / "echo.cs"
                child.write_text('using System; using System.IO; using System.Text; class Check { '
                                 'static void Main(string[] args) { var a = new string[args.Length+2]; '
                                 'a[0]=Environment.GetEnvironmentVariable("DOTNET_ROOT"); '
                                 'a[1]=Environment.GetEnvironmentVariable("DOTNET_ROOT_X64"); '
                                 'Array.Copy(args,0,a,2,args.Length); File.WriteAllLines('
                                 'Environment.GetEnvironmentVariable("GMPDT_TEST_CAPTURE"), '
                                 'Array.ConvertAll(a,s=>Convert.ToBase64String(Encoding.UTF8.GetBytes(s)))); }}',
                                 encoding="utf-8")
                subprocess.run([csc, "/nologo", "/target:winexe", "/out:" + str(app / "GMPDT.exe"), child], check=True)
                (runtime / "dotnet.exe").touch()  # Only the child is a test double; bootstrapper is real.
            else:
                wrapper = root / "GMPDT"
                shutil.copyfile(BOOT / "GMPDT.sh", wrapper)
                wrapper.chmod(0o755)
                (runtime / "dotnet").touch(mode=0o755)
                child = app / "GMPDT"
                child.write_text('#!/bin/sh\nprintf "%s\\0" "$DOTNET_ROOT" "$DOTNET_ROOT_X64" "$@" '
                                 '> "$GMPDT_TEST_CAPTURE"\n', encoding="utf-8")
                child.chmod(0o755)
            args = ["a picture.png", "", 'one"two', "a folder ending in " + "\\", "é Ω"]
            env = {**os.environ, "DOTNET_ROOT": "wrong", "DOTNET_ROOT_X64": "wrong",
                   "GMPDT_TEST_CAPTURE": str(capture)}
            subprocess.run([wrapper, *args], env=env, cwd=root.parent, check=True, timeout=15)
            limit = time.monotonic() + 10
            while not capture.exists() and time.monotonic() < limit:
                time.sleep(.05)
            if windows:
                actual = [base64.b64decode(v).decode() for v in capture.read_text(encoding="utf-8-sig").splitlines()]
            else:
                actual = [v.decode() for v in capture.read_bytes().split(b"\0")[:-1]]
            self.assertEqual([str(runtime), str(runtime), *args], actual)


if __name__ == "__main__":
    unittest.main(verbosity=2)
