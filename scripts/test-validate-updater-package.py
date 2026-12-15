#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Exercise the release preflight using ordinary ZIP and tar.gz packages."""
import gzip
import hashlib
import io
from pathlib import Path
import runpy
import subprocess
import sys
import tarfile
import tempfile
import unittest
import zipfile

SCRIPT = Path(__file__).with_name("validate-updater-package.py")
VALIDATOR = runpy.run_path(str(SCRIPT))
COMMIT = "1234567890" * 4


def write_package(root, rid, inventory=True):
    suffix = ".exe" if rid == "win-x64" else ""
    files = dict.fromkeys(VALIDATOR["REQUIRED"], b"fixture")
    for name in ("GMPDT", "mcp/GMPDT.Mcp", "updater/GMPDT.UpdateHelper"):
        files[name + suffix] = b"fixture"
    files["docs/example.txt"] = b"a" * (2 * VALIDATOR["READ_CHUNK_BYTES"] + 7)
    files["BUILD-INFO.txt"] = (
        f"Commit: {COMMIT}\nRuntime: {rid}\n"
        "Configuration: framework-dependent unified distribution\n"
    ).encode()
    files["PACKAGE-FILES.txt"] = "\n".join(
        name for name in files if inventory or name != "docs/example.txt"
    ).encode()
    if rid == "win-x64":
        archive = root / "GMPDT-win-x64.zip"
        with zipfile.ZipFile(archive, "w") as z:
            for name, contents in files.items():
                z.writestr("GMPDT/" + name, contents)
    else:
        archive = root / "GMPDT-linux-x64.tar.gz"
        with tarfile.open(archive, "w:gz") as t:
            for name, contents in files.items():
                entry = tarfile.TarInfo("GMPDT/" + name)
                entry.size = len(contents)
                t.addfile(entry, io.BytesIO(contents))
    return archive


class UpdaterPackageTests(unittest.TestCase):
    def check_package(self, archive, rid, checksum):
        sums = archive.parent / "SHA256SUMS.txt"
        sums.write_text(f"{checksum}  {archive.name}\n", encoding="ascii")
        return subprocess.run(
            [sys.executable, SCRIPT, "--archive", archive, "--rid", rid,
             "--commit", COMMIT, "--tag", "unified-" + COMMIT[:7], "--checksums", sums],
            capture_output=True, text=True, timeout=20,
        )

    def test_both_package_formats_keep_only_metadata_and_still_verify(self):
        with tempfile.TemporaryDirectory() as scratch:
            for rid in ("win-x64", "linux-x64"):
                with self.subTest(rid=rid):
                    archive = write_package(Path(scratch), rid)
                    files = VALIDATOR["read_payload"](archive)
                    self.assertIsNone(files["docs/example.txt"])
                    self.assertIsNone(files["GMPDT.Linux.dll"])
                    self.assertIn(rid.encode(), files["BUILD-INFO.txt"])
                    self.assertIn(b"docs/example.txt", files["PACKAGE-FILES.txt"])
                    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
                    result = self.check_package(archive, rid, digest)
                    self.assertEqual(result.returncode, 0, result.stderr)
                    self.assertIn("validation passed", result.stdout)

    def test_both_platforms_reject_a_download_above_the_updater_size_limit(self):
        for rid in ("win-x64", "linux-x64"):
            with self.subTest(rid=rid), tempfile.TemporaryDirectory() as scratch:
                archive = Path(scratch) / VALIDATOR["ASSET_NAMES"][rid]
                # Sparse file is a normal release-size boundary fixture. The
                # validator must reject it before opening the container.
                with archive.open("wb") as stream:
                    stream.truncate(VALIDATOR["MAX_DOWNLOAD_BYTES"] + 1)
                result = self.check_package(archive, rid, "0" * 64)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn("no larger than 256 MiB", result.stderr)
                with archive.open("r+b") as stream:
                    stream.truncate(VALIDATOR["MAX_DOWNLOAD_BYTES"])
                VALIDATOR["verify_download_asset"](archive, rid)

    def test_renamed_portable_archive_is_not_discoverable(self):
        with tempfile.TemporaryDirectory() as scratch:
            archive = write_package(Path(scratch), "win-x64")
            renamed = archive.rename(archive.with_name("GMPDT-windows.zip"))
            with renamed.open("rb") as stream:
                digest = hashlib.file_digest(stream, "sha256").hexdigest()
            result = self.check_package(renamed, "win-x64", digest)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("expects the asset name GMPDT-win-x64.zip", result.stderr)

    def test_linux_tar_must_actually_be_gzip_compressed(self):
        with tempfile.TemporaryDirectory() as scratch:
            archive = write_package(Path(scratch), "linux-x64")
            archive.write_bytes(gzip.decompress(archive.read_bytes()))
            digest = hashlib.sha256(archive.read_bytes()).hexdigest()
            result = self.check_package(archive, "linux-x64", digest)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("gzip-compressed tar", result.stderr)

    def test_both_formats_still_reject_an_incorrect_inventory_or_checksum(self):
        with tempfile.TemporaryDirectory() as scratch:
            for rid in ("win-x64", "linux-x64"):
                with self.subTest(rid=rid):
                    root = Path(scratch)
                    archive = write_package(root, rid, inventory=False)
                    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
                    result = self.check_package(archive, rid, digest)
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn("does not match payload files", result.stderr)
                    archive = write_package(root, rid)
                    result = self.check_package(archive, rid, "0" * 64)
                    self.assertNotEqual(result.returncode, 0)
                    self.assertIn("no correct line", result.stderr)


if __name__ == "__main__":
    unittest.main(verbosity=2)
