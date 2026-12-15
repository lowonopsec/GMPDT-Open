# SPDX-License-Identifier: GPL-3.0-or-later
"""Verify the extracted Linux archive's launcher registration in an isolated XDG tree."""
import hashlib
import os
from pathlib import Path
import subprocess
import tempfile


def smoke_linux_app_menu(payload):
    payload = Path(payload).resolve()
    launcher = payload / "GMPDT"
    installer = payload / "GMPDT-linux-menu.sh"
    if not installer.is_file():
        raise RuntimeError("Extracted Linux archive is missing its app-menu installer")
    original_launcher = hashlib.sha256(launcher.read_bytes()).digest()
    with tempfile.TemporaryDirectory(prefix="gmpdt app menu smoke ") as scratch:
        data = Path(scratch) / "data"
        env = {**os.environ, "XDG_DATA_HOME": str(data)}
        entry = data / "applications/io.github.lowonopsec.GMPDT.desktop"
        icon = data / "icons/hicolor/64x64/apps/io.github.lowonopsec.GMPDT.png"
        command = ["bash", str(installer)]
        subprocess.run(command, cwd=payload, env=env, check=True, timeout=15)
        lines = entry.read_text(encoding="utf-8").splitlines()
        if (lines.count(f'Exec="{launcher}"') != 1 or
                "Icon=io.github.lowonopsec.GMPDT" not in lines or
                not icon.read_bytes().startswith(b"\x89PNG\r\n\x1a\n")):
            raise RuntimeError("Linux app-menu entry does not target the extracted launcher and icon")
        subprocess.run([*command, "--uninstall"], cwd=payload, env=env, check=True, timeout=15)
        if (entry.exists() or icon.exists() or not os.access(launcher, os.X_OK) or
                hashlib.sha256(launcher.read_bytes()).digest() != original_launcher):
            raise RuntimeError("Linux app-menu removal left a shortcut or changed the launcher")
