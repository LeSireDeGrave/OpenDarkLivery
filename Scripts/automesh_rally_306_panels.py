# SPDX-License-Identifier: GPL-3.0-or-later
"""Rebuild the 306 II Maxi hood, windshield and roof from local Rally templates."""

import argparse
import hashlib
import json
from dataclasses import dataclass
from pathlib import Path

import cv2
import numpy as np
import trimesh
from PIL import Image


ATLAS_SIZE = 4096
STEPS = 48
WHEELBASE = 2.580


@dataclass(frozen=True)
class Panel:
    name: str
    atlas: str
    seed: tuple[int, int]
    corners: tuple[tuple[int, int], ...]
    crown: float


# The corners are picked in the 4096 px filaires, with the same physical order
# on all three islands: front left, rear left, rear right, front right.
PANELS = (
    Panel("capot", "Body", (550, 1700), ((271, 1146), (1093, 1124), (1093, 2354), (271, 2335)), .025),
    Panel("pare-brise", "Windows", (2060, 800), ((790, 393), (1108, 1566), (2988, 1566), (3308, 393)), .015),
    Panel("pavillon", "Body", (2200, 1700), ((1641, 1256), (2833, 1256), (2833, 2225), (1641, 2225)), .045),
)

# Width, height and sweep of each transverse edge are initial estimates from
# the published three-quarter views. Longitudinal stations are relative to the
# axle midpoint, with +Z forward, and use the 2.580 m wheelbase as a scale.
STATIONS = (
    (WHEELBASE / 2 + .465, 1.29, .707, .065),
    (WHEELBASE / 2 - .635, 1.37, .864, .045),
    (WHEELBASE / 2 - 1.245, 1.16, 1.270, .038),
    (WHEELBASE / 2 - 2.485, 1.12, 1.259, .027),
)


def contour_for(path, panels):
    with Image.open(path) as image:
        if image.size != (ATLAS_SIZE, ATLAS_SIZE):
            raise ValueError(f"Expected a 4096 × 4096 filaire: {path}")
        wire = np.asarray(image.convert("L"))
    contours, _ = cv2.findContours((wire > 20).astype(np.uint8), cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)
    for panel in panels:
        matching = [c for c in contours if cv2.pointPolygonTest(c, panel.seed, False) > 0]
        if len(matching) != 1 or cv2.contourArea(matching[0]) < 100_000:
            raise ValueError(f"Could not isolate the official contour of {panel.name}")
        yield panel.name, matching[0][:, 0].astype(np.float64)


def atlas_patch(contour, corner_hints, u, v):
    hints = np.asarray(corner_hints)
    corners = np.argmin(np.sum((contour[:, None] - hints) ** 2, axis=2), axis=0)
    if len(set(corners)) != 4 or np.max(np.linalg.norm(contour[corners] - hints, axis=1)) > 40:
        raise ValueError("The four seam anchors do not match the extracted contour")
    distances = (np.roll(corners, -1) - corners) % len(contour)
    if distances.sum() != len(contour):
        contour = contour[::-1]
        corners = len(contour) - 1 - corners
        distances = (np.roll(corners, -1) - corners) % len(contour)
        if distances.sum() != len(contour):
            raise ValueError("The contour anchors are out of order")

    def edge(index, parameter):
        points = contour[(corners[index] + np.arange(distances[index] + 1)) % len(contour)]
        arc = np.r_[0, np.cumsum(np.linalg.norm(np.diff(points, axis=0), axis=1))]
        return np.stack([np.interp(parameter * arc[-1], arc, points[:, axis]) for axis in (0, 1)], axis=-1)

    a, b, c, d = contour[corners]
    u2, v2 = u[..., None], v[..., None]
    bilinear = (1 - v2) * ((1 - u2) * a + u2 * b) + v2 * ((1 - u2) * d + u2 * c)
    return (1 - v2) * edge(0, u) + v2 * edge(2, 1 - u) + (1 - u2) * edge(3, 1 - v) + u2 * edge(1, v) - bilinear


def cross_section(station, lateral):
    z, width, height, sweep = station
    return np.stack((width * lateral / 2, height - .027 * lateral**2, z - sweep * lateral**2), axis=-1)


def surface(index, u, v):
    lateral = 2 * v - 1
    entry = cross_section(STATIONS[index], lateral)
    exit = cross_section(STATIONS[index + 1], lateral)
    position = (1 - u[..., None]) * entry + u[..., None] * exit
    position[..., 1] += PANELS[index].crown * 4 * u * (1 - u) * (1 - .75 * lateral**2)
    return position


def triangles(steps=STEPS):
    indices = np.arange((steps + 1) ** 2).reshape(steps + 1, steps + 1)
    a, b = indices[:-1, :-1], indices[1:, :-1]
    c, d = indices[:-1, 1:], indices[1:, 1:]
    return np.stack((np.stack((a, b, c), -1), np.stack((b, d, c), -1)), -2).reshape(-1, 3)


def overlap(contour, grid):
    perimeter = np.vstack((grid[0], grid[1:, -1], grid[-1, -2::-1], grid[-2:0:-1, 0]))
    x, y, width, height = cv2.boundingRect(contour.astype(np.int32))
    bounds = (height + 4, width + 4)
    offset = np.array([x - 2, y - 2])
    official = cv2.fillPoly(np.zeros(bounds, np.uint8), [(contour - offset).astype(np.int32)], 1)
    reconstructed = cv2.fillPoly(np.zeros(bounds, np.uint8), [np.rint(perimeter - offset).astype(np.int32)], 1)
    return np.count_nonzero(official & reconstructed) / np.count_nonzero(official | reconstructed)


def write_glb(path, patches, faces):
    colors = {"Body": [214, 214, 214, 255], "Windows": [33, 71, 87, 255]}
    scene = trimesh.Scene()
    for panel, positions, uvs in patches:
        material = trimesh.visual.material.PBRMaterial(name=panel.atlas, baseColorFactor=colors[panel.atlas],
                                                        metallicFactor=0, roughnessFactor=.45)
        texcoords = uvs.reshape(-1, 2) / ATLAS_SIZE
        texcoords[:, 1] = 1 - texcoords[:, 1]  # Trimesh flips V when serializing to glTF.
        visual = trimesh.visual.texture.TextureVisuals(uv=texcoords, material=material)
        mesh = trimesh.Trimesh(vertices=positions.reshape(-1, 3), faces=faces, visual=visual, process=False)
        scene.add_geometry(mesh, node_name=panel.name, geom_name=panel.name)
    path.write_bytes(trimesh.exchange.gltf.export_glb(scene, include_normals=True))


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("body", type=Path)
    parser.add_argument("windows", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    paths = {"Body": args.body, "Windows": args.windows}
    contours = {}
    for atlas, path in paths.items():
        contours.update(contour_for(path, (panel for panel in PANELS if panel.atlas == atlas)))
    u, v = np.meshgrid(np.linspace(0, 1, STEPS + 1), np.linspace(0, 1, STEPS + 1))
    faces = triangles()
    patches = []
    measurements = []
    for index, panel in enumerate(PANELS):
        contour = contours[panel.name]
        uv = atlas_patch(contour, panel.corners, u, v)
        position = surface(index, u, v)
        coords = uv.reshape(-1, 2)[faces]
        ab, ac = coords[:, 1] - coords[:, 0], coords[:, 2] - coords[:, 0]
        area = ab[:, 0] * ac[:, 1] - ab[:, 1] * ac[:, 0]
        folded = np.count_nonzero(area * np.sign(np.median(area)) <= 0)
        if folded:
            raise ValueError(f"{panel.name}: {folded} folded or degenerate UV triangles")
        measurements.append({"panel": panel.name, "atlas": panel.atlas, "triangles": len(faces),
                             "silhouette_iou_uv": overlap(contour, uv), "folded_uv_triangles": int(folded)})
        patches.append((panel, position, uv))
    seams = [float(np.max(np.linalg.norm(first[1][:, -1] - second[1][:, 0], axis=1)))
             for first, second in zip(patches, patches[1:])]
    args.output.mkdir(parents=True, exist_ok=True)
    write_glb(args.output / "sections.glb", patches, faces)
    report = {"status": "experimental", "wheelbase_m": WHEELBASE, "stations_m": STATIONS,
              "templates_sha256": {atlas: sha256(path) for atlas, path in paths.items()},
              "panels": measurements, "maximum_seam_gap_m": seams}
    (args.output / "mesures.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
