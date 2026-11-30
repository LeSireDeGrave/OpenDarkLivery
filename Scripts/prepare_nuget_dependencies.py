#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Prepare the exact ODL NuGet feed from authorized GitHub sources."""

import hashlib
import os
import struct
import subprocess
import sys
import tempfile
import zipfile
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
FEED = ROOT / "artifacts/odl-bascule-008/restore/exact"
AVALONIA_REPO = "https://github.com/LeSireDeGrave/OpenDarkGrave.git"
AVALONIA_REV = "504ed7f6e105127893a169fa622443b8f037b320"
AVALONIA_NAME = "Avalonia.Skia.12.1.1.1-odg.3.nupkg"
AVALONIA_HASH = "da5cd287929ada0b601291dbbaa1a3194fd40205fca507aa542e90dc18c66dc6"
VECTOR_REPO = "https://github.com/LeSireDeGrave/OpenDark.VectorCore.git"
VECTOR_REV = "3fdee9000967a8fcc1b7f5db0d382c0309d079a4"
VECTOR_NAME = "OpenDark.VectorCore.0.1.0-advancedcompact001.1.nupkg"
VECTOR_HASH = "20986a856adaebfbd080ea2f542bea1617c9259b19ee5a57fddef12ef0f03f43"


def verify(data, expected, name):
    digest = hashlib.sha256(data).hexdigest()
    if digest != expected:
        raise ValueError(f"{name}: SHA-256 {digest}, expected {expected}")


def avalonia_package(work):
    repo = work / "odg"
    subprocess.run(["git", "init", "--bare", "--quiet", str(repo)], check=True)
    subprocess.run(["git", "remote", "add", "origin", AVALONIA_REPO], cwd=repo, check=True)
    subprocess.run(["git", "config", "remote.origin.promisor", "true"], cwd=repo, check=True)
    subprocess.run(["git", "config", "remote.origin.partialclonefilter", "blob:none"], cwd=repo, check=True)
    subprocess.run(["git", "fetch", "--quiet", "--no-tags", "--depth", "1",
                    "--filter=blob:none", "origin", AVALONIA_REV], cwd=repo, check=True)
    path = f"ThirdParty/AvaloniaSkiaPatch/feed/{AVALONIA_NAME}"
    return subprocess.check_output(["git", "show", f"{AVALONIA_REV}:{path}"], cwd=repo)


def vector_package(work):
    repo = work / "vectorcore"
    subprocess.run(["git", "clone", "--quiet", "--depth", "1",
                    "--single-branch", "--branch", "main", VECTOR_REPO, str(repo)], check=True)
    head = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=repo, text=True).strip()
    if head != VECTOR_REV:
        # The upstream recipe requires the exact published origin/main ref.
        # Reconstruct that ref only in this temporary clone from its immutable commit.
        subprocess.run(["git", "fetch", "--no-tags", "--depth", "1", "origin", VECTOR_REV], cwd=repo, check=True)
        subprocess.run(["git", "checkout", "--detach", VECTOR_REV], cwd=repo, check=True)
        subprocess.run(["git", "update-ref", "refs/remotes/origin/main", VECTOR_REV], cwd=repo, check=True)
    targets = work / "VectorCore.targets"
    targets.write_text("<Project />", encoding="utf-8")
    env = dict(os.environ, DirectoryBuildTargetsPath=str(targets))
    output = repo / "artifacts" / "odl-package"
    subprocess.run([sys.executable, str(repo / "packaging/build_advancedcompact001.py"),
                    "--revision", VECTOR_REV, "--output", str(output)], cwd=repo, env=env, check=True)
    package = output / "feed" / VECTOR_NAME
    data = bytearray(package.read_bytes())
    # NuGet writes the wall-clock time into these unsigned ZIP headers.
    # Restore the timestamp of the package pinned by packages.lock.json.
    time = (22 << 11) | (12 << 5) | (16 // 2)
    date = ((2026 - 1980) << 9) | (11 << 5) | 18
    with zipfile.ZipFile(package) as archive:
        if ".signature.p7s" in archive.namelist():
            raise ValueError("Signed package cannot be normalized.")
        central = archive.start_dir
        for entry in archive.infolist():
            local = entry.header_offset
            if data[local:local + 4] != b"PK\x03\x04" or data[central:central + 4] != b"PK\x01\x02":
                raise ValueError("Unexpected ZIP header.")
            struct.pack_into("<HH", data, local + 10, time, date)
            struct.pack_into("<HH", data, central + 12, time, date)
            central += 46 + sum(struct.unpack_from("<HHH", data, central + 28))
    return data


def main():
    if subprocess.check_output(["dotnet", "--version"], text=True).strip() != "10.0.400":
        raise SystemExit("Install and select .NET SDK 10.0.400 for the qualified packages.")
    FEED.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="odl-nuget-") as directory:
        work = Path(directory)
        for name, digest, get_package in (
            (AVALONIA_NAME, AVALONIA_HASH, avalonia_package),
            (VECTOR_NAME, VECTOR_HASH, vector_package),
        ):
            target = FEED / name
            if target.is_file():
                verify(target.read_bytes(), digest, name)
            else:
                data = get_package(work)
                verify(data, digest, name)
                with target.open("xb") as file:
                    file.write(data)
            print(f"{name} verified: {digest}", flush=True)


if __name__ == "__main__":
    main()
