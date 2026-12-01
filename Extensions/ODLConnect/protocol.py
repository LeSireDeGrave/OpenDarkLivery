# SPDX-License-Identifier: GPL-3.0-only
"""Version 1 of the ODL Connect local directory exchange."""

import hashlib
import json
import os
from pathlib import Path
import re
import struct
import uuid

SOURCE = "source.json"
RESULT = "result.json"
HEX = re.compile(r"[0-9a-f]{64}")
VERSION = 1


def new_id():
    return str(uuid.uuid4())


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def read(directory, name):
    with (directory / name).open("r", encoding="utf-8-sig") as stream:
        data = json.load(stream)
    if not isinstance(data, dict) or type(data.get("version")) is not int or data["version"] != VERSION:
        raise ValueError(f"{name} · version ODL Connect incompatible")
    checked_id(data.get("channel"))
    return data


def publish(directory, name, data):
    pending = directory / f".odl-{uuid.uuid4().hex}.tmp"
    try:
        with pending.open("w", encoding="utf-8") as stream:
            json.dump(data, stream, ensure_ascii=False, sort_keys=True, indent=2, allow_nan=False)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(pending, directory / name)
    finally:
        pending.unlink(missing_ok=True)


def checked_id(value):
    try:
        identity = uuid.UUID(value)
    except (ValueError, TypeError, AttributeError) as error:
        raise ValueError("Identifiant de liaison invalide") from error
    if identity.int == 0:
        raise ValueError("Identifiant de liaison vide")
    return str(identity)


def checked_asset(directory, name, digest, family, extension):
    if not isinstance(digest, str) or not HEX.fullmatch(digest):
        raise ValueError("Empreinte invalide")
    if name != f"{family}-{digest}.{extension}":
        raise ValueError("Nom de ressource invalide dans le dossier d’échange")
    target = directory / name
    if target.resolve().parent != directory.resolve() or not target.is_file() or sha256(target) != digest:
        raise ValueError(f"Ressource modifiée, externe au dossier ou manquante · {name}")
    return target


def glb_description(path):
    with path.open("rb") as stream:
        magic, version, size = struct.unpack("<4sII", stream.read(12))
        length, chunk = struct.unpack("<I4s", stream.read(8))
        if magic != b"glTF" or version != 2 or size != path.stat().st_size or chunk != b"JSON" or length > size - 20:
            raise ValueError("Le fichier transmis n’est pas un GLB 2.0 valide")
        return json.loads(stream.read(length).decode("utf-8"))
