#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Generate a separate paint UV channel for an uncompressed automobile GLB."""

import argparse
import copy
import hashlib
import json
import os
import struct
import uuid
from pathlib import Path

import numpy as np
import xatlas


KINDS = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4}
FORMATS = {5120: "i1", 5121: "u1", 5122: "<i2", 5123: "<u2", 5125: "<u4", 5126: "<f4"}


class Glb:
    def __init__(self, path):
        source = path.read_bytes()
        identifier, version, length, size, kind = struct.unpack_from("<5I", source)
        if (identifier, version, length, kind) != (0x46546C67, 2, len(source), 0x4E4F534A):
            raise ValueError("A GLB 2.0 file is required")
        self.digest = hashlib.sha256(source).hexdigest()
        self.scene = json.loads(source[20:20 + size])
        extent, kind = struct.unpack_from("<2I", source, 20 + size)
        if (kind != 0x004E4942 or 28 + size + extent != len(source) or len(self.scene["buffers"]) != 1
                or "uri" in self.scene["buffers"][0]):
            raise ValueError("A self-contained GLB with one binary buffer is required")
        if {"KHR_draco_mesh_compression", "EXT_meshopt_compression", "KHR_meshopt_compression"} & set(
                self.scene.get("extensionsRequired", ())):
            raise ValueError("Decode the geometry compression before generating an atlas")
        self.data = bytearray(source[28 + size:])

    def read(self, index):
        accessor = self.scene["accessors"][index]
        if "sparse" in accessor:
            raise ValueError("Sparse accessors require expansion before atlas generation")
        view = self.scene["bufferViews"][accessor["bufferView"]]
        if view.get("buffer", 0) != 0 or view.get("extensions"):
            raise ValueError("Unsupported buffer view in paint geometry")
        width = KINDS[accessor["type"]]
        dtype = np.dtype(FORMATS[accessor["componentType"]])
        return np.ndarray((accessor["count"], width), dtype=dtype, buffer=self.data,
                          offset=view.get("byteOffset", 0) + accessor.get("byteOffset", 0),
                          strides=(view.get("byteStride", width * dtype.itemsize), dtype.itemsize)).copy()

    def append(self, array, material, target):
        payload = np.ascontiguousarray(array).tobytes()
        view = len(self.scene["bufferViews"])
        start = len(self.data)
        self.data.extend(payload)
        self.data.extend(b"\0" * ((-len(self.data)) % 4))
        self.scene["bufferViews"].append({"buffer": 0, "byteOffset": start, "byteLength": len(payload), "target": target})
        accessor = {key: copy.deepcopy(value) for key, value in material.items()
                    if key not in {"bufferView", "byteOffset", "sparse"}}
        accessor.update(bufferView=view, count=len(array))
        self.scene["accessors"].append(accessor)
        return len(self.scene["accessors"]) - 1

    def write(self, path):
        self.scene["buffers"][0]["byteLength"] = len(self.data)
        raw = json.dumps(self.scene, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
        raw += b" " * ((-len(raw)) % 4)
        staged = path.with_name(f".{path.name}.{uuid.uuid4().hex}.tmp")
        try:
            with staged.open("xb") as stream:
                stream.write(struct.pack("<5I", 0x46546C67, 2, 28 + len(raw) + len(self.data), len(raw), 0x4E4F534A))
                stream.write(raw)
                stream.write(struct.pack("<2I", len(self.data), 0x004E4942))
                stream.write(self.data)
            os.replace(staged, path)
        finally:
            staged.unlink(missing_ok=True)


def node_matrix(node):
    if "matrix" in node:
        return np.asarray(node["matrix"], dtype=np.float64).reshape((4, 4), order="F")
    x, y, z, w = node.get("rotation", (0, 0, 0, 1))
    result = np.eye(4)
    result[:3, :3] = np.asarray([
        [1 - 2 * (y*y + z*z), 2 * (x*y - z*w), 2 * (x*z + y*w)],
        [2 * (x*y + z*w), 1 - 2 * (x*x + z*z), 2 * (y*z - x*w)],
        [2 * (x*z - y*w), 2 * (y*z + x*w), 1 - 2 * (x*x + y*y)],
    ]) * node.get("scale", (1, 1, 1))
    result[:3, 3] = node.get("translation", (0, 0, 0))
    return result


def instances(scene):
    def visit(index, parent, ancestors):
        if index in ancestors:
            raise ValueError("Cyclic glTF node hierarchy")
        node = scene["nodes"][index]
        matrix = parent @ node_matrix(node)
        if "mesh" in node:
            yield index, matrix
        for child in node.get("children", []):
            yield from visit(child, matrix, ancestors | {index})
    for index in scene["scenes"][scene.get("scene", 0)].get("nodes", []):
        yield from visit(index, np.eye(4), set())


def geometry(glb, primitive, matrix):
    source = glb.read(primitive["attributes"]["POSITION"])
    points = source @ matrix[:3, :3].T + matrix[:3, 3]
    source_indices = glb.read(primitive["indices"]) if "indices" in primitive else np.arange(len(points))
    faces = source_indices.reshape(-1, 3)
    if not np.isfinite(points).all() or (faces.size and (faces.min() < 0 or faces.max() >= len(points))):
        raise ValueError("Non-finite or invalid geometry in paint primitives")
    return points, faces


def quality(points, triangles, uv, resolution):
    vectors = points[triangles][:, 1:] - points[triangles][:, :1]
    area3 = np.linalg.norm(np.cross(vectors[:, 0], vectors[:, 1]), axis=1)
    u = uv[:, 1:] - uv[:, :1]
    area2 = u[:, 0, 0] * u[:, 1, 1] - u[:, 1, 0] * u[:, 0, 1]
    valid = (area3 > 1e-12) & (np.abs(area2) > 1e-14)
    vectors, area3, area2, u = vectors[valid], area3[valid], area2[valid], u[valid]
    if not len(area2):
        raise ValueError("Atlas contains no non-degenerate triangles")
    tangents = np.linalg.norm(vectors[:, 0], axis=1)
    basis = np.zeros((len(u), 2, 2))
    basis[:, 0, 0] = tangents
    basis[:, 0, 1] = (vectors[:, 0] * vectors[:, 1]).sum(axis=1) / tangents
    basis[:, 1, 1] = area3 / tangents
    stretch = np.linalg.svd(u.transpose((0, 2, 1)) @ np.linalg.inv(basis), compute_uv=False)
    density = np.sqrt(np.abs(area2) / area3) * resolution
    return {
        "nonDegenerateFaces": int(valid.sum()),
        "surface3d": float(area3.sum() / 2),
        "atlasAreaBeforeOverlapUnion": float(np.abs(area2).sum() / 2),
        "texelsPerUnitP10P50P90": np.percentile(density, [10, 50, 90]).tolist(),
        "anisotropyP50P95": np.percentile(stretch[:, 0] / stretch[:, 1], [50, 95]).tolist(),
        "negativeUvWinding": int((area2 < 0).sum()),
    }


def chart_hint(points, triangles, box_min, box_max):
    corners = points[triangles]
    vectors = corners[:, 1:] - corners[:, :1]
    normal = np.cross(vectors[:, 0], vectors[:, 1])
    area = np.linalg.norm(normal, axis=1)
    if not area.sum():
        return "autre"
    center = (corners.mean(axis=1) * area[:, None]).sum(axis=0) / area.sum()
    relative = (center - box_min) / np.maximum(box_max - box_min, 1e-8)
    main = normal.sum(axis=0)
    axis = np.argmax(np.abs(main))
    if axis == 1 and main[1] > 0:
        return "capot" if relative[2] > .67 else "pavillon" if relative[1] > .65 else "dessus arrière"
    if axis == 0:
        return "flanc +X" if relative[0] > .5 else "flanc −X"
    if axis == 2:
        return "face avant" if relative[2] > .5 else "face arrière"
    return "autre"


def generate(glb, selected, resolution, padding):
    scene = glb.scene
    observed_materials = set()
    channel = 1 + max((int(key.removeprefix("TEXCOORD_")) for mesh in scene["meshes"]
                       for primitive in mesh["primitives"] for key in primitive["attributes"]
                       if key.startswith("TEXCOORD_")), default=-1)
    packed = xatlas.Atlas()
    work = []
    rewritten_nodes = set()
    for node_index, matrix in instances(scene):
        node = scene["nodes"][node_index]
        original_mesh = scene["meshes"][node["mesh"]]
        mesh = copy.deepcopy(original_mesh)
        rewrites = []
        for primitive in mesh["primitives"]:
            if "material" not in primitive:
                continue
            name = scene["materials"][primitive["material"]].get("name", "")
            if name not in selected:
                continue
            if primitive.get("mode", 4) != 4 or primitive.get("extensions"):
                raise ValueError("Paint primitives must be uncompressed triangle lists")
            observed_materials.add(name)
            points, faces = geometry(glb, primitive, matrix)
            # Use shared geometric vertices for charting only. The final GLB uses each original corner's attributes.
            rounded = np.rint(points / 1e-6).astype(np.int64)
            _, unique, inverse = np.unique(rounded, axis=0, return_index=True, return_inverse=True)
            welded = inverse[faces]
            vec = points[faces][:, 1:] - points[faces][:, :1]
            nondegenerate = np.linalg.norm(np.cross(vec[:, 0], vec[:, 1]), axis=1) > 1e-12
            nondegenerate &= (welded[:, 0] != welded[:, 1]) & (welded[:, 0] != welded[:, 2]) & (welded[:, 1] != welded[:, 2])
            _, distinct = np.unique(np.sort(welded[nondegenerate], axis=1), return_index=True, axis=0)
            kept = np.flatnonzero(nondegenerate)[np.sort(distinct)]
            if not len(kept):
                raise ValueError(f"No non-degenerate geometry in {name}")
            packed.add_mesh(points[unique].astype(np.float32), welded[kept].astype(np.uint32))
            rewrites.append((primitive, name, node.get("name", original_mesh.get("name", "")), points, faces, welded, kept))
        if rewrites:
            if node_index in rewritten_nodes:
                raise ValueError("A paint node has multiple parents in the active scene")
            rewritten_nodes.add(node_index)
            node["mesh"] = len(scene["meshes"])
            scene["meshes"].append(mesh)
            work.extend(rewrites)
    if absent := selected - observed_materials:
        raise ValueError(f"Paint materials absent from active scene: {', '.join(sorted(absent))}")
    chart = xatlas.ChartOptions()
    chart.max_iterations = 3
    chart.fix_winding = True
    pack = xatlas.PackOptions()
    pack.resolution = resolution
    pack.padding = padding
    pack.rotate_charts_to_axis = False
    pack.rotate_charts = False
    packed.generate(chart_options=chart, pack_options=pack)
    if packed.atlas_count != 1:
        raise ValueError(f"xatlas returned {packed.atlas_count} textures; a single atlas is required")

    extent = max(resolution, packed.width, packed.height)
    scale = np.array([packed.width / extent, packed.height / extent])
    results = []
    box_min = np.stack([item[3].min(axis=0) for item in work]).min(axis=0)
    box_max = np.stack([item[3].max(axis=0) for item in work]).max(axis=0)
    for index, (primitive, name, node_name, points, faces, welded, kept) in enumerate(work):
        mapping, mapped_faces, coordinates = packed[index]
        if not np.array_equal(mapping[mapped_faces], welded[kept]):
            raise ValueError("xatlas changed face order or winding during charting")
        uv = np.zeros((*faces.shape, 2), dtype=np.float32)
        uv[kept] = (coordinates * scale)[mapped_faces]
        # Duplicate only the vertices whose paint UV differs. Earlier channels and all other attributes retain their corner values.
        pair = np.column_stack((faces.ravel(), uv.reshape(-1, 2)))
        _, representatives, remap = np.unique(pair, axis=0, return_index=True, return_inverse=True)
        corners = faces.ravel()[representatives]
        for attributes in [primitive["attributes"], *primitive.get("targets", [])]:
            for key, accessor in list(attributes.items()):
                attributes[key] = glb.append(glb.read(accessor)[corners], scene["accessors"][accessor], 34962)
        # glTF texture-coordinate attribute sets must be consecutive even when an original primitive omitted one.
        for missing in range(channel):
            key = f"TEXCOORD_{missing}"
            if key not in primitive["attributes"]:
                primitive["attributes"][key] = glb.append(np.zeros((len(corners), 2), dtype="<f4"),
                    {"type": "VEC2", "componentType": 5126}, 34962)
        primitive["attributes"][f"TEXCOORD_{channel}"] = glb.append(uv.reshape(-1, 2)[representatives],
            {"type": "VEC2", "componentType": 5126}, 34962)
        primitive["indices"] = glb.append(remap.astype("<u4"), {"type": "SCALAR", "componentType": 5125}, 34963)
        chart_count = packed.get_mesh_chart_count(index)
        regions = {}
        for chart_index in range(chart_count):
            chart_faces = packed.get_mesh_chart(index, chart_index).faces
            hint = chart_hint(points, faces[kept[chart_faces]], box_min, box_max)
            regions[hint] = regions.get(hint, 0) + 1
        results.append({"material": name, "node": node_name, "triangles": len(faces), "chartedFaces": len(kept),
                        "charts": chart_count, "regionHints": regions, **quality(points, faces, uv, resolution)})
    provenance = {
        "sourceSha256": glb.digest, "uvSet": channel, "resolution": resolution,
        "packingWidth": packed.width, "packingHeight": packed.height, "charts": packed.chart_count,
        "actualPaddingTexels": padding * resolution / extent, "utilization": packed.utilization,
        "generator": f"xatlas {xatlas.__version__}", "materials": results,
    }
    scene["asset"].setdefault("extras", {})["odlIndependentPaintUv"] = {
        key: value for key, value in provenance.items() if key != "materials"
    }
    return provenance


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("target", type=Path)
    parser.add_argument("--material", action="append", required=True, help="Name of an authorized paint material; repeat as needed")
    parser.add_argument("--resolution", type=int, required=True, help="Square texture size in texels")
    parser.add_argument("--padding", type=int, default=8, help="Requested gutter in texels")
    args = parser.parse_args()
    if args.resolution < 1 or args.padding < 0 or args.padding * 2 >= args.resolution or args.resolution > 2**32 - 1:
        parser.error("Choose a positive resolution representable by xatlas and a nonnegative gutter smaller than half that size")
    if args.source.resolve() == args.target.resolve() or args.source.resolve() == args.target.with_suffix(".json").resolve():
        parser.error("The original and the output must be separate files")
    glb = Glb(args.source)
    result = generate(glb, set(args.material), args.resolution, args.padding)
    args.target.parent.mkdir(parents=True, exist_ok=True)
    glb.write(args.target)
    args.target.with_suffix(".json").write_text(json.dumps(result, indent=2, ensure_ascii=False), encoding="utf-8")
    print(json.dumps(result))


if __name__ == "__main__":
    main()
