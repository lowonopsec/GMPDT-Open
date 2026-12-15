#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Validate a GMPDT portable archive against the in-app updater's rules.

Mirrors, independently of the C# implementation:
- UpdateFeed portable asset name, download size, and tag form (when given), and
- UpdateStaging.ValidatePayload + PackageContentSeal bounds: required
  editor/bridge/updater files, exact 3-line BUILD-INFO.txt (<=512 bytes;
  trailing newline optional, matching File.ReadAllLines), and
  PACKAGE-FILES.txt inventory equality (<=512 KiB), per-component path
  safety, symlink/link rejection, and per-file/total size caps;
plus optional SHA256SUMS verification. It deliberately does NOT check
GitHub-side discovery state (latest-release selection, tag-to-commit
resolution, descendant comparison) — scripts/publish-github-release.py
enforces the tag/commit binding before uploading. Exits nonzero with a
clear message on any failure, so CI can gate publication on it.
This script never publishes anything.
"""
import argparse
import hashlib
import re
import tarfile
import zipfile
from pathlib import Path

REQUIRED = [
    "GMPDT.Linux.dll", "GMPDT.Linux.deps.json", "GMPDT.Linux.runtimeconfig.json",
    "mcp/GMPDT.Mcp.dll", "PACKAGE-FILES.txt", "BUILD-INFO.txt",
    "updater/GMPDT.UpdateHelper.dll",
    "updater/GMPDT.UpdateHelper.deps.json", "updater/GMPDT.UpdateHelper.runtimeconfig.json",
]


def fail(message):
    raise SystemExit(f"validate-updater-package: {message}")


# UpdateFeed.ReadRequiredAsset rejects larger downloads before extraction.
MAX_DOWNLOAD_BYTES = 256 * 1024 * 1024
ASSET_NAMES = {"win-x64": "GMPDT-win-x64.zip", "linux-x64": "GMPDT-linux-x64.tar.gz"}
MAX_FILE_BYTES = 192 * 1024 * 1024   # PackageContentSeal.MaxFileBytes
MAX_TOTAL_BYTES = 768 * 1024 * 1024  # PackageContentSeal.MaxTotalBytes
MAX_FILES = 4096                     # PackageContentSeal.MaxFiles
READ_CHUNK_BYTES = 1024 * 1024
METADATA_LIMITS = {"BUILD-INFO.txt": 512, "PACKAGE-FILES.txt": 512 * 1024}
_PAX_KEYS = {"path", "mtime", "atime", "ctime", "uid", "gid", "uname", "gname"}


def _component_ok(part):
    # Mirror UpdateStaging.IsSafeComponent.
    if not (1 <= len(part) <= 200) or part[0] == " " or part[-1] in (".", " "):
        return False
    if part in (".", ".."):
        return False
    if not all(c.isascii() and (c.isalnum() or c in "-_. ()[]+@") for c in part):
        return False
    stem = part.split(".", 1)[0].rstrip(" ").upper()
    if stem in ("CON", "PRN", "AUX", "NUL"):
        return False
    return not (len(stem) == 4 and stem[:3] in ("COM", "LPT") and stem[3] in "123456789")


def verify_download_asset(archive, rid):
    canonical = ASSET_NAMES[rid]
    if archive.name != canonical:
        fail(f"updater expects the asset name {canonical}, not {archive.name}")
    if not archive.is_file():
        fail(f"portable archive not found: {archive}")
    size = archive.stat().st_size
    if not 0 < size <= MAX_DOWNLOAD_BYTES:
        fail(f"{archive.name} must be nonempty and no larger than 256 MiB for the in-app updater")


def read_payload(archive):
    """Verify archive entries and retain only the bytes of the two metadata files."""
    files = {}
    total = 0

    def add(rel, size, open_entry):
        nonlocal total
        if rel in files:
            fail(f"duplicate archive entry: {rel}")
        if any(not _component_ok(part) for part in rel.split("/")):
            fail(f"unsafe archive entry path: {rel}")
        if size > MAX_FILE_BYTES or total + size > MAX_TOTAL_BYTES:
            fail(f"archive entry exceeds updater size limits: {rel}")
        limit = METADATA_LIMITS.get(rel)
        if limit is not None and size > limit:
            fail(f"{rel} exceeds the updater's {limit}-byte limit")
        total += size
        with open_entry() as entry:
            if limit is not None:
                files[rel] = entry.read(limit + 1)
            else:
                # Read through EOF so ZIP CRC and decompression errors still surface.
                while entry.read(READ_CHUNK_BYTES):
                    pass
                files[rel] = None

    if archive.suffix == ".zip":
        with zipfile.ZipFile(archive) as z:
            infos = z.infolist()
            if len(infos) > MAX_FILES:
                fail("archive entry count exceeds updater limits")
            for info in infos:
                name = info.filename
                if info.is_dir():
                    continue
                if ((info.external_attr >> 16) & 0xF000) == 0xA000:
                    fail(f"archive contains a symbolic link: {name}")
                if not name.startswith("GMPDT/"):
                    fail(f"unexpected archive entry outside GMPDT/: {name}")
                rel = name[len("GMPDT/"):]
                add(rel, info.file_size, lambda: z.open(info))
    else:
        with tarfile.open(archive, "r:gz") as t:
            members = t.getmembers()
            if len([m for m in members if m.isfile()]) > MAX_FILES:
                fail("archive entry count exceeds updater limits")
            for m in members:
                if m.pax_headers:
                    bad_keys = set(m.pax_headers) - _PAX_KEYS
                    if bad_keys:
                        fail(f"archive entry {m.name} has unsupported PAX headers: {sorted(bad_keys)}")
                if m.isdir():
                    continue
                if not m.isfile():
                    fail(f"archive contains a linked or unsupported entry: {m.name}")
                if not m.name.startswith("GMPDT/"):
                    fail(f"unexpected archive entry outside GMPDT/: {m.name}")
                rel = m.name[len("GMPDT/"):]
                add(rel, m.size, lambda: t.extractfile(m))
    return files


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--archive", required=True, help="GMPDT-win-x64.zip or GMPDT-linux-x64.tar.gz")
    ap.add_argument("--rid", required=True, choices=["win-x64", "linux-x64"])
    ap.add_argument("--commit", required=True, help="full 40-hex commit the archive was built from")
    ap.add_argument("--tag", help="release tag being published (must be unified-<commit[:7]> when given)")
    ap.add_argument("--checksums", help="optional SHA256SUMS.txt to verify the archive line against")
    args = ap.parse_args()

    if not re.fullmatch(r"[0-9a-f]{40}", args.commit):
        fail("--commit must be 40 lowercase hex characters")
    if args.tag is not None and args.tag != "unified-" + args.commit[:7]:
        fail(f"tag '{args.tag}' is not discoverable by existing updaters (expected unified-{args.commit[:7]})")

    suffix = ".exe" if args.rid == "win-x64" else ""
    launcher = "GMPDT.exe" if args.rid == "win-x64" else "GMPDT"
    required = [launcher, f"mcp/GMPDT.Mcp{suffix}", f"updater/GMPDT.UpdateHelper{suffix}"] + REQUIRED

    archive = Path(args.archive)
    verify_download_asset(archive, args.rid)
    try:
        files = read_payload(archive)
    except (OSError, EOFError, tarfile.TarError, zipfile.BadZipFile) as error:
        fail(f"could not read {archive.name} as a {'ZIP' if suffix else 'gzip-compressed tar'} archive: {error}")
    missing = [r for r in required if r not in files]
    if missing:
        fail(f"payload is missing required files: {missing}")

    expected_info = (
        f"Commit: {args.commit}\n"
        f"Runtime: {args.rid}\n"
        "Configuration: framework-dependent unified distribution\n"
    )
    actual_info = files["BUILD-INFO.txt"].decode("utf-8", errors="replace")
    # File.ReadAllLines semantics: a trailing newline is optional.
    if actual_info.splitlines() != expected_info.splitlines():
        fail(f"BUILD-INFO.txt must be exactly:\n{expected_info}got:\n{actual_info!r}")

    inventory = files["PACKAGE-FILES.txt"].decode("utf-8", errors="strict").splitlines()
    if len(inventory) != len(set(inventory)):
        fail("PACKAGE-FILES.txt contains duplicates")
    if set(inventory) != set(files):
        fail(f"PACKAGE-FILES.txt does not match payload files (only in inventory: {sorted(set(inventory) - set(files))[:5]}, "
             f"only in payload: {sorted(set(files) - set(inventory))[:5]})")

    if args.checksums:
        sums = Path(args.checksums).read_text().splitlines()
        archive = Path(args.archive)
        name = archive.name
        with archive.open("rb") as stream:
            want = hashlib.file_digest(stream, "sha256").hexdigest()
        found = [ln.split()[0] for ln in sums if len(ln.split()) == 2 and ln.split()[1] == name]
        if found != [want]:
            fail(f"SHA256SUMS.txt has no correct line for {name}")

    print(f"OK {args.archive}: updater discovery + staging validation passed "
          f"(commit {args.commit[:7]}, {len(files)} payload files)")


if __name__ == "__main__":
    main()
