# SPDX-License-Identifier: GPL-3.0-only
"""Native Blender 5 test to run against the installed ODL Connect ZIP."""

import importlib
from pathlib import Path
import sys

import bpy


args = sys.argv[sys.argv.index("--") + 1:]
mode, output = args[:2]
output = Path(output)
exchange = output / "exchange"
project = output / "CarConcept-ODL-Connect.blend"
addon = importlib.import_module("bl_ext.user_default.odl_connect")
bridge = addon.bridge
protocol = addon.protocol


def original_state():
    return {obj[bridge.OBJECT]: bridge.fingerprint(obj) for obj in bpy.context.scene.objects
            if obj.type == "MESH" and obj.get(bridge.OBJECT)}


if mode == "send":
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if not hasattr(bpy.types.Scene, "odl_connect"):
        assert bpy.ops.preferences.addon_enable(module=addon.__name__) == {"FINISHED"}
    assert bpy.ops.import_scene.gltf(filepath=args[2]) == {"FINISHED"}
    bpy.context.scene.name = "Car Concept · ODL Connect"
    settings = bpy.context.scene.odl_connect
    settings.executable = args[3]
    settings.project_path = str(output / "CarConcept-ODL-Connect.odl")
    bpy.context.view_layer.update()
    body = next(obj for obj in bpy.context.scene.objects if obj.type == "MESH"
                and len(obj.data.uv_layers) > 2 and any(
                    slot.material and slot.material.name == "Paint 1 Carmine" for slot in obj.material_slots))
    settings.preferred_uv = body.data.uv_layers[2].name
    settings.directory = str(output / "blender-test" / "selected")
    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    bpy.context.view_layer.objects.active = body
    assert bpy.ops.odl_connect.send(selected=True) == {"FINISHED"}
    selected = protocol.read(bridge.directory(settings), protocol.SOURCE)
    assert len(selected["objects"]) == 1 and selected["selected"]
    assert selected["objects"][0]["id"] == body[bridge.OBJECT]
    settings.channel = ""
    settings.directory = str(exchange)
    assert bpy.ops.odl_connect.send(uv_only=True) == {"FINISHED"}
    source = protocol.read(exchange, protocol.SOURCE)
    assert len(source["objects"]) > 1
    assert any(item["name"] == "Paint 1 Carmine" and item["uvs"][2]["preferred"] for item in source["materials"])
    assert protocol.read(exchange, "uv.json")["model"] == source["model"]
    bpy.ops.object.camera_add(location=(6, -6, 4))
    bpy.context.object.name = "Caméra originale de contrôle"
    bpy.context.scene.camera = bpy.context.object
    body.modifiers.new("Modificateur original de contrôle", "TRIANGULATE")
    body.keyframe_insert(data_path="location", frame=1)
    bpy.ops.wm.save_as_mainfile(filepath=str(project))
    print(f"ODL_CONNECT_SEND_OK objets={len(source['objects'])}, matériaux={len(source['materials'])}, uv={settings.preferred_uv}")
elif mode == "receive":
    bpy.ops.wm.open_mainfile(filepath=str(project))
    bpy.context.preferences.filepaths.save_version = 0
    source = protocol.read(exchange, protocol.SOURCE)
    settings = bpy.context.scene.odl_connect
    original = original_state()
    original_objects = len(bpy.context.scene.objects)
    original_materials = {mat.name: (len(mat.node_tree.nodes), len(mat.node_tree.links))
                          for mat in bpy.data.materials if mat.node_tree and mat.users}
    latest = protocol.read(exchange, protocol.RESULT)
    first = protocol.read(exchange, "first-result.json")
    assert len(first["atlases"]) == len(latest["atlases"]) == 2 and first["revision"] != latest["revision"]
    protocol.publish(exchange, protocol.RESULT, first)
    try:
        assert bpy.ops.odl_connect.receive() == {"FINISHED"}
        assert settings.status.startswith("2 texture(s)")
        root, _, result = bridge.current_result(settings)
        decorated = protocol.checked_asset(root, result["decorated"]["file"], result["decorated"]["sha256"], "decorated", "glb")
        glb = protocol.glb_description(decorated)
        assert len(glb["materials"]) > 2 and any("normalTexture" in mat for mat in glb["materials"])
    finally:
        protocol.publish(exchange, protocol.RESULT, latest)
    materials = bridge.identifiers(bpy.data.materials, bridge.MATERIAL, False)
    initial = {slot["material_id"]: bridge.overlay_node(materials[slot["material_id"]], slot["material_id"]).image
               for slot in first["atlases"]}
    assert bridge.receive(bpy.context.scene, automatic=True) == 1
    assert bridge.receive(bpy.context.scene, automatic=True) == 0
    assert sum(bridge.overlay_node(materials[token], token).image != image for token, image in initial.items()) == 1
    assert len(bpy.context.scene.objects) == original_objects and original_state() == original
    assert bpy.context.scene.camera.name == "Caméra originale de contrôle"
    assert any(obj.animation_data and obj.animation_data.action for obj in bpy.context.scene.objects)
    assert any(obj.modifiers.get("Modificateur original de contrôle") for obj in bpy.context.scene.objects)
    updated = {materials[token].name for token in initial}
    for name in set(original_materials) - updated:
        tree = bpy.data.materials[name].node_tree
        assert (len(tree.nodes), len(tree.links)) == original_materials[name], name
    first_object = next(obj for obj in bpy.context.scene.objects if obj.get(bridge.OBJECT))
    uv = first_object.data.uv_layers[0].uv[0]
    x, y = uv.vector
    uv.vector = (x + .01, y)
    try:
        bridge.receive(bpy.context.scene)
    except ValueError as error:
        assert "Géométrie, UV ou matériaux modifiés" in str(error)
    else:
        raise AssertionError("Une incompatibilité UV aurait dû arrêter la réception")
    finally:
        uv.vector = (x, y)
    bpy.ops.wm.save_as_mainfile(filepath=str(project))
    bpy.ops.wm.open_mainfile(filepath=str(project))
    assert original_state() == original
    materials = bridge.identifiers(bpy.data.materials, bridge.MATERIAL, False)
    for slot in latest["atlases"]:
        token = slot["material_id"]
        node = bridge.overlay_node(materials[token], token)
        assert node.image.packed_file and list(node.image.size) == [slot["width"], slot["height"]]
    assert bridge.receive(bpy.context.scene) == 0
    protocol.publish(exchange, protocol.RESULT, first)
    try:
        assert bpy.ops.odl_connect.import_decorated() == {"FINISHED"}
        assert len(bpy.context.scene.objects) > original_objects
    finally:
        protocol.publish(exchange, protocol.RESULT, latest)
    print("ODL_CONNECT_RECEIVE_OK textures=2 puis 1, atlas intacts, objets et UV inchangés, GLB décoré importé")
else:
    raise ValueError(mode)
