#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Prepare a reference GLB with a non-overlapping paint atlas for AutoMesh tests."""

import argparse
import json
import struct
from pathlib import Path

import numpy as np
import xatlas


def prepare(source, target):
    raw = source.read_bytes()
    magic, version, length, size, kind = struct.unpack_from("<5I", raw)
    if (magic, version, length, kind) != (0x46546C67, 2, len(raw), 0x4E4F534A):
        raise ValueError(f"{source} is not a GLB 2.0 file")
    scene = json.loads(raw[20 : 20 + size])
    binary = bytearray(raw[28 + size :])
    materials = scene["materials"]
    body = next(node for node in scene["nodes"] if node["name"] == "Body")
    if {"matrix", "scale", "rotation", "translation"} & body.keys():
        raise ValueError("This benchmark expects a body mesh in the reference frame")
    mesh = scene["meshes"][body["mesh"]]
    paint = [primitive for primitive in mesh["primitives"]
             if materials[primitive["material"]]["name"].startswith("Paint_")]

    def read(index):
        accessor = scene["accessors"][index]
        view = scene["bufferViews"][accessor["bufferView"]]
        components = {"SCALAR": 1, "VEC3": 3}[accessor["type"]]
        dtype = np.dtype({5123: "<u2", 5125: "<u4", 5126: "<f4"}[accessor["componentType"]])
        return np.ndarray((accessor["count"], components), dtype=dtype, buffer=binary,
                          offset=view.get("byteOffset", 0) + accessor.get("byteOffset", 0),
                          strides=(view.get("byteStride", components * dtype.itemsize), dtype.itemsize)).copy()

    positions = []
    normals = []
    faces = []
    offset = 0
    for primitive in paint:
        positions.append(read(primitive["attributes"]["POSITION"]))
        normals.append(read(primitive["attributes"]["NORMAL"]))
        faces.append(read(primitive["indices"]).reshape(-1, 3).astype(np.uint32) + offset)
        offset += len(positions[-1])
    positions = np.vstack(positions)
    normals = np.vstack(normals)
    faces = np.vstack(faces)

    atlas = xatlas.Atlas()
    atlas.add_mesh(positions, faces, normals)
    pack = xatlas.PackOptions()
    pack.padding = 8
    atlas.generate(pack_options=pack)
    if atlas.atlas_count != 1:
        raise ValueError(f"Paint was packed into {atlas.atlas_count} textures")
    mapping, indices, uv = atlas[0]
    if len(indices) != len(faces) or not np.array_equal(mapping[indices], faces):
        raise ValueError("Parameterization changed source triangle positions or winding")

    def append(array, kind, component, extrema=False):
        payload = np.ascontiguousarray(array).tobytes()
        start = len(binary)
        binary.extend(payload)
        binary.extend(b"\0" * ((-len(binary)) % 4))
        view = len(scene["bufferViews"])
        scene["bufferViews"].append({"buffer": 0, "byteOffset": start, "byteLength": len(payload)})
        accessor = {"bufferView": view, "componentType": component, "count": len(array), "type": kind}
        if extrema:
            accessor.update(min=array.min(axis=0).tolist(), max=array.max(axis=0).tolist())
        index = len(scene["accessors"])
        scene["accessors"].append(accessor)
        return index

    paint_index = len(materials)
    materials.append({"name": "AutoMesh benchmark paint", "doubleSided": True,
                      "pbrMetallicRoughness": materials[paint[0]["material"]]["pbrMetallicRoughness"]})
    mesh["primitives"] = [primitive for primitive in mesh["primitives"] if primitive not in paint]
    mesh["primitives"].append({
        "attributes": {"POSITION": append(positions[mapping], "VEC3", 5126, extrema=True),
                       "NORMAL": append(normals[mapping], "VEC3", 5126),
                       "TEXCOORD_0": append(uv.astype("<f4"), "VEC2", 5126)},
        "indices": append(indices.astype("<u4").reshape(-1), "SCALAR", 5125),
        "material": paint_index,
    })
    scene["buffers"][0]["byteLength"] = len(binary)
    encoder = json.dumps(scene, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    encoder += b" " * ((-len(encoder)) % 4)
    target.write_bytes(struct.pack("<5I", magic, version, 28 + len(encoder) + len(binary), len(encoder), kind)
                       + encoder + struct.pack("<2I", len(binary), 0x004E4942) + binary)
    metadata = {
        "name": scene["asset"]["extras"]["title"],
        "credit": scene["asset"]["copyright"],
        "modification": "UV xatlas ajouté aux surfaces Paint, géométrie conservée.",
        "material": paint_index,
        "wheels": {node["name"]: node["translation"] for node in scene["nodes"] if node["name"].startswith("Wheel_")},
        "paintTriangles": len(faces),
        "charts": atlas.chart_count,
    }
    target.with_suffix(".json").write_text(json.dumps(metadata, indent=2, ensure_ascii=False), encoding="utf-8")
    print(json.dumps(metadata))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("target", type=Path)
    args = parser.parse_args()
    prepare(args.source, args.target)
