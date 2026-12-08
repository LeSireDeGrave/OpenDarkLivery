# SPDX-License-Identifier: GPL-3.0-or-later
"""Fit TRELLIS geometry in the metric frame of a previously calibrated AutoMesh."""

import argparse
from itertools import product
import json
from pathlib import Path

import numpy as np
from scipy.spatial import cKDTree
import trimesh


def align(candidate, guide):
    source_points, _ = trimesh.sample.sample_surface(candidate, 16000, seed=17)
    target_points, _ = trimesh.sample.sample_surface(guide, 16000, seed=17)
    target_tree = cKDTree(target_points)
    _, axes = np.linalg.eigh(np.cov(source_points.T))
    axes = axes[:, [1, 0, 2]]  # lateral, vertical, longitudinal
    center = source_points.mean(axis=0)
    best = None
    for signs in product((-1, 1), repeat=3):
        rotation = axes * signs
        if np.linalg.det(rotation) < 0:
            continue
        oriented = (candidate.vertices - center) @ rotation
        low, high = oriented.min(axis=0), oriented.max(axis=0)
        raw_dimensions = high - low
        scales = guide.extents / raw_dimensions
        translation = (guide.bounds[0] + guide.bounds[1] - (low + high) * scales) / 2
        samples = ((source_points - center) @ rotation) * scales + translation
        scores = np.concatenate((target_tree.query(samples)[0], cKDTree(samples).query(target_points)[0]))
        score = float(np.quantile(scores, .65))
        if best is None or score < best[0]:
            best = (score, oriented * scales + translation, rotation, scales, translation, raw_dimensions)
    score, vertices, rotation, scales, translation, raw_dimensions = best
    return trimesh.Trimesh(vertices=vertices, faces=candidate.faces, process=False), {
        "guide_fit_p65_m": score,
        "raw_width_height_length_divided_by_length": (raw_dimensions / raw_dimensions[2]).tolist(),
        "guide_width_height_length_m": guide.extents.tolist(),
        "scale_per_axis": scales.tolist(),
        "rotation": rotation.tolist(),
        "source_center": center.tolist(),
        "translation_m": translation.tolist(),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("guide", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    candidate = trimesh.load(args.candidate, force="scene", process=False).to_geometry()
    guide = trimesh.load(args.guide, force="scene", process=False).to_geometry()
    result, report = align(candidate, guide)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    result.export(args.output)
    args.output.with_suffix(".json").write_text(json.dumps(report, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
