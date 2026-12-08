# SPDX-License-Identifier: GPL-3.0-or-later
"""Prepare public reference images or render untextured AI mesh comparisons."""
import math
import sys
from itertools import product
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector


def render(asset, folder, input_image, reverse_direction=False, extra_inputs=False, neutral_input=False):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if asset.suffix.lower() == ".obj":
        bpy.ops.wm.obj_import(filepath=str(asset))
    else:
        bpy.ops.import_scene.gltf(filepath=str(asset))
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    scene = bpy.context.scene
    roots = [(obj, obj.matrix_world.copy()) for obj in scene.objects if obj.parent is None]
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.render.resolution_x = scene.render.resolution_y = 768
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = input_image
    scene.render.image_settings.color_mode = "RGBA"
    shading = scene.display.shading
    shading.light = "STUDIO"
    shading.color_type = "MATERIAL" if input_image and not neutral_input else "SINGLE"
    shading.single_color = (.61, .61, .61)
    shading.show_shadows = False
    shading.show_cavity = False
    shading.background_type = "WORLD"
    scene.world = bpy.data.worlds.new("Fond de diagnostic")
    scene.world.color = (.055, .065, .085)
    bpy.ops.object.camera_add()
    camera = bpy.context.object
    scene.camera = camera
    camera.data.type = "ORTHO"
    angles = [("trois-quarts", 38, 19)] if input_image else [
        ("trois-quarts", 38, 19), ("profil", 90, 3), ("arriere", 220, 17)
    ]
    if extra_inputs:
        angles = [("entree", 38, 19), ("entree-arriere", 215, 22), ("entree-laterale", 89, 11)]
    def aim(degrees, elevation):
        bounds = [obj.matrix_world @ Vector(vertex) for obj in meshes for vertex in obj.bound_box]
        low = Vector(min(point[axis] for point in bounds) for axis in range(3))
        high = Vector(max(point[axis] for point in bounds) for axis in range(3))
        center = (low + high) / 2
        scale = max(high - low)
        camera.data.ortho_scale = scale * 1.18
        camera.data.clip_start = scale * .01
        camera.data.clip_end = scale * 10
        azimuth, pitch = map(math.radians, (degrees, elevation))
        eye = Vector((math.sin(azimuth) * math.cos(pitch), -math.cos(azimuth) * math.cos(pitch), math.sin(pitch)))
        camera.location = center + 2.5 * scale * eye
        camera.rotation_euler = (-eye).to_track_quat("-Z", "Y").to_euler()

    def orient():
        points = np.asarray([tuple(obj.matrix_world @ vertex.co) for obj in meshes for vertex in obj.data.vertices])
        _, vectors = np.linalg.eigh(np.cov(points.T))
        axes = vectors[:, [1, 2, 0]]
        side = 192
        probe = folder / "orientation-probe.png"
        def place(rotation):
            matrix = Matrix(rotation.tolist()).to_4x4()
            for obj, original in roots:
                obj.matrix_world = matrix @ original
            bpy.context.view_layer.update()

        def alpha(path):
            image = bpy.data.images.load(str(path), check_existing=False)
            if tuple(image.size) != (side, side):
                image.scale(side, side)
            pixels = np.array(image.pixels[:], dtype=np.float32)[3::4] > .5
            bpy.data.images.remove(image)
            return pixels

        target = alpha(folder / "entree.png")
        scene.render.resolution_x = scene.render.resolution_y = side
        scene.render.film_transparent = True
        scene.render.filepath = str(probe)
        scores = []
        for signs in product((-1, 1), repeat=3):
            rotation = (axes * signs).T
            if np.linalg.det(rotation) < 0:
                continue
            place(rotation)
            aim(38, 19)
            bpy.ops.render.render(write_still=True)
            predicted = alpha(probe)
            score = np.count_nonzero(predicted & target) / max(1, np.count_nonzero(predicted | target))
            scores.append((score, rotation))
        score, rotation = max(scores, key=lambda result: result[0])
        if reverse_direction:
            rotation = np.diag([-1, -1, 1]) @ rotation
        place(rotation)
        scene.render.resolution_x = scene.render.resolution_y = 768
        scene.render.film_transparent = False
        print(f"{asset.stem}: orientation rigidly aligned for comparison, automatic silhouette score {score:.3f}")

    if not input_image and asset.stem != "original" and (folder / "entree.png").is_file():
        orient()
    for label, degrees, elevation in angles:
        aim(degrees, elevation)
        name = f"{label}.png" if extra_inputs else "entree.png" if input_image else f"{asset.stem}-{label}.png"
        scene.render.filepath = str(folder / name)
        bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    mode, raw_asset, raw_folder = sys.argv[sys.argv.index("--") + 1:]
    folder = Path(raw_folder).resolve()
    folder.mkdir(parents=True, exist_ok=True)
    render(Path(raw_asset).resolve(), folder, mode in {"input", "input-views", "input-gray-views"},
           reverse_direction=mode == "compare-flip", extra_inputs=mode in {"input-views", "input-gray-views"},
           neutral_input=mode == "input-gray-views")
