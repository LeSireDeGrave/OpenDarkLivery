# SPDX-License-Identifier: GPL-3.0-or-later
"""Render opaque copies of the same diagnostic GLBs tested in the ODL Studio."""
import math
import sys
from pathlib import Path

import bpy
from mathutils import Vector


def main(folder):
    results = folder / "blender"
    results.mkdir(exist_ok=True)
    for version in ("012", "015"):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.gltf(filepath=str(folder / f"gris-{version}.glb"))
        scene = bpy.context.scene
        scene.render.engine = "BLENDER_WORKBENCH"
        scene.render.resolution_x = 1100
        scene.render.resolution_y = 760
        scene.render.resolution_percentage = 100
        shading = scene.display.shading
        shading.light = "STUDIO"
        shading.color_type = "SINGLE"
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
        camera.data.ortho_scale = 6.2
        for label, degrees, elevation in (("avant", 0, 2), ("profil", 90, 2), ("trois-quarts", 38, 18)):
            azimuth, pitch = map(math.radians, (degrees, elevation))
            eye = Vector((math.sin(azimuth) * math.cos(pitch), -math.cos(azimuth) * math.cos(pitch), math.sin(pitch)))
            camera.location = 8 * eye
            camera.rotation_euler = (-eye).to_track_quat("-Z", "Y").to_euler()
            scene.render.filepath = str(results / f"{version}-{label}.png")
            bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    for path in sys.argv[sys.argv.index("--") + 1:]:
        main(Path(path).resolve())
