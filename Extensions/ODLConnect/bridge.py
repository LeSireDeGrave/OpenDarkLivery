# SPDX-License-Identifier: GPL-3.0-only
"""Blender-side matching and non-destructive material updates."""

from array import array
import hashlib
import json
import os
from pathlib import Path
import struct
import sys
import uuid

import bpy

from . import protocol

OBJECT = "odl_connect_object"
MATERIAL = "odl_connect_material"
OVERLAY = "odl_connect_overlay"
ROLE = "odl_connect_role"
HASH = "odl_connect_sha256"
UV = "odl_connect_uv"


def directory(settings):
    if not settings.directory.strip():
        raise ValueError("Choisissez le dossier local ODL Connect")
    root = Path(bpy.path.abspath(settings.directory)).resolve()
    if os.name == "nt" and str(root).startswith("\\\\"):
        raise ValueError("Choisissez un dossier d’échange sur un disque local")
    return root


def identifiers(items, field, assign):
    table = {}
    for data in items:
        value = data.get(field)
        if not value:
            if not assign:
                continue
            if data.library is not None:
                raise ValueError(f"{data.name} · créez une copie locale du bloc de données lié")
            value = data[field] = protocol.new_id()
        key = protocol.checked_id(value)
        if key in table and table[key] != data:
            raise ValueError(f"Identifiant dupliqué · {table[key].name} / {data.name}")
        table[key] = data
    return table


def fingerprint(obj):
    mesh = obj.data
    digest = hashlib.sha256()

    def store(kind, item_count, collection, attribute):
        digest.update(struct.pack("<Q", item_count))
        values = array(kind, [0]) * item_count
        collection.foreach_get(attribute, values)
        if sys.byteorder != "little":
            values.byteswap()
        digest.update(values)

    store("f", len(mesh.vertices) * 3, mesh.vertices, "co")
    store("i", len(mesh.loops), mesh.loops, "vertex_index")
    store("i", len(mesh.polygons), mesh.polygons, "loop_start")
    store("i", len(mesh.polygons), mesh.polygons, "loop_total")
    store("i", len(mesh.polygons), mesh.polygons, "material_index")
    digest.update(json.dumps([slot.material.get(MATERIAL) if slot.material else None
                              for slot in obj.material_slots], ensure_ascii=True).encode("ascii"))
    for layer in mesh.uv_layers:
        digest.update(json.dumps(layer.name, ensure_ascii=True).encode("ascii"))
        store("f", len(layer.uv) * 2, layer.uv, "vector")
    return digest.hexdigest()


def send(context, *, selected=False, uv_only=False, preferred_uv="", width=1024, height=1024):
    settings = context.scene.odl_connect
    if context.mode != "OBJECT":
        raise ValueError("Passez en mode Objet pour envoyer un modèle stable")
    root = directory(settings)
    root.mkdir(parents=True, exist_ok=True)
    if (root / protocol.SOURCE).exists():
        previous = protocol.read(root, protocol.SOURCE)
        if previous["channel"] != settings.channel:
            raise ValueError("Ce dossier appartient à une autre liaison. Choisissez un dossier vide")
    if not settings.channel:
        settings.channel = protocol.new_id()
    scope = context.selected_objects if selected else context.view_layer.objects
    objects = [obj for obj in scope if obj.type == "MESH" and obj.visible_get(view_layer=context.view_layer)]
    if not objects:
        raise ValueError("Aucun objet maillé visible dans le périmètre choisi")
    object_ids = identifiers(objects, OBJECT, True)
    materials = {slot.material for obj in objects for slot in obj.material_slots if slot.material}
    material_ids = identifiers(materials, MATERIAL, True)
    # Read the exported GLB table. Blender may split one material into several
    # glTF indices. An ordinal is accepted only when all its uses agree.
    pending = root / f".odl-{uuid.uuid4().hex}.glb"
    try:
        result = bpy.ops.export_scene.gltf(
            filepath=str(pending), check_existing=False, export_format="GLB",
            use_selection=selected, use_visible=True, use_active_scene=True,
            export_extras=True, export_texcoords=True, export_normals=True,
            export_materials="EXPORT", export_apply=False,
            export_animations=False, export_cameras=False, export_hierarchy_full_collections=True,
        )
        if "FINISHED" not in result:
            raise ValueError("Blender n’a pas terminé l’export GLB")
        glb = protocol.glb_description(pending)
        bindings, used = bindings_from_glb(glb, object_ids, material_ids, preferred_uv)
        digest = protocol.sha256(pending)
        name = f"model-{digest}.glb"
        target = root / name
        if target.is_file():
            protocol.checked_asset(root, name, digest, "model", "glb")
        else:
            os.replace(pending, target)
        manifest = {
            "version": protocol.VERSION, "channel": settings.channel, "model": name, "model_sha256": digest,
            "name": context.scene.name, "selected": selected, "width": width, "height": height,
            "objects": [{"id": key, "name": obj.name, "fingerprint": fingerprint(obj)} for key, obj in sorted(used.items())],
            "materials": bindings,
        }
        if uv_only:
            protocol.publish(root, "uv.json", {**manifest, "materials": bindings})
        protocol.publish(root, protocol.SOURCE, manifest)
    finally:
        pending.unlink(missing_ok=True)
    settings.last_revision = ""
    settings.status = f"{len(used)} objet(s) · {len(bindings)} affectation(s) reconnue(s)"
    return manifest


def bindings_from_glb(glb, objects, materials, preferred):
    uses = {}
    used = {}
    for node in glb.get("nodes", []):
        token = node.get("extras", {}).get(OBJECT)
        if "mesh" not in node or token not in objects:
            continue
        obj = objects[token]
        used[token] = obj
        for primitive in glb["meshes"][node["mesh"]]["primitives"]:
            index = primitive.get("material")
            if index is None:
                continue
            attributes = primitive["attributes"]
            names = tuple(layer.name for layer in obj.data.uv_layers)
            candidate = {i: name for i, name in enumerate(names) if f"TEXCOORD_{i}" in attributes}
            if index in uses:
                candidate = {i: name for i, name in candidate.items() if uses[index].get(i) == name}
            uses[index] = candidate
    bindings = []
    for i, declaration in enumerate(glb.get("materials", [])):
        token = declaration.get("extras", {}).get(MATERIAL)
        if token not in materials or not uses.get(i):
            continue
        maps = [{"index": index, "name": name, "preferred": bool(preferred and name == preferred)}
                for index, name in sorted(uses[i].items())]
        bindings.append({"index": i, "id": token, "name": materials[token].name, "uvs": maps})
    if not used:
        raise ValueError("Le GLB ne contient aucun objet identifié")
    return bindings, used


def current_result(settings):
    root = directory(settings)
    result = protocol.read(root, protocol.RESULT)
    source = protocol.read(root, protocol.SOURCE)
    if result["channel"] != settings.channel or source["channel"] != settings.channel:
        raise ValueError("Cette livrée appartient à une autre liaison")
    if result.get("source_sha256") != source.get("model_sha256"):
        raise ValueError("Le modèle ou l’atlas de référence a changé. Réassociez explicitement le projet ODL")
    protocol.checked_id(result.get("revision"))
    project = protocol.checked_id(result.get("project"))
    if settings.project_id and settings.project_id != project:
        raise ValueError("Ce résultat vient d’un autre projet ODL. Utilisez un dossier de liaison distinct")
    return root, source, result


def verify_objects(scene, source):
    objects = identifiers([obj for obj in scene.objects if obj.type == "MESH"], OBJECT, False)
    matched = []
    for expected in source["objects"]:
        obj = objects.get(protocol.checked_id(expected["id"]))
        if obj is None or fingerprint(obj) != expected["fingerprint"]:
            raise ValueError(f"Géométrie, UV ou matériaux modifiés · {expected['name']}. Envoyez une nouvelle référence")
        matched.append(obj)
    return matched


def surface_socket(material):
    if not material.use_nodes or material.node_tree is None:
        return None
    tree = material.node_tree
    outputs = [node for node in tree.nodes if node.type == "OUTPUT_MATERIAL" and node.is_active_output]
    shaders = {link.from_node for output in outputs for link in output.inputs["Surface"].links}
    if len(shaders) != 1:
        return None
    shader = next(iter(shaders))
    return shader.inputs.get("Base Color") if shader.type == "BSDF_PRINCIPLED" else None


def overlay_node(material, token):
    if material.node_tree is None:
        return None
    previous = [node for node in material.node_tree.nodes
                if node.get(OVERLAY) == token and node.get(ROLE) == "image" and node.type == "TEX_IMAGE"]
    if len(previous) > 1:
        raise ValueError(f"Nœuds ODL dupliqués · {material.name}")
    return previous[0] if previous else None


def add_overlay(material, token, uv_name):
    if not material.use_nodes:
        material.use_nodes = True
    tree = material.node_tree
    socket = surface_socket(material)
    image = tree.nodes.new("ShaderNodeTexImage")
    uv = tree.nodes.new("ShaderNodeUVMap")
    image.label = "ODL Connect · Livrée"
    uv.label = "ODL Connect · " + uv_name
    uv.uv_map = uv_name
    for node, role in [(image, "image"), (uv, "uv")]:
        node[OVERLAY], node[ROLE] = token, role
    tree.links.new(uv.outputs["UV"], image.inputs["Vector"])
    if socket is None:
        image.label = "ODL · raccorder la livrée manuellement"
        return image, False
    shader = socket.node
    image.location = (shader.location.x - 540, shader.location.y - 260)
    uv.location = (image.location.x - 170, image.location.y)
    previous = next(iter(socket.links), None)
    mix = tree.nodes.new("ShaderNodeMixRGB")
    mix.label = "ODL Connect · Couleur d’origine et livrée"
    mix[OVERLAY], mix[ROLE] = token, "mix"
    mix.location = (shader.location.x - 235, shader.location.y)
    mix.inputs[1].default_value = socket.default_value
    if previous:
        tree.links.new(previous.from_socket, mix.inputs[1])
    tree.links.new(image.outputs["Color"], mix.inputs[2])
    tree.links.new(image.outputs["Alpha"], mix.inputs[0])
    tree.links.new(mix.outputs[0], socket)
    return image, True


def receive(scene, *, automatic=False):
    settings = scene.odl_connect
    root, source, result = current_result(settings)
    if automatic and settings.last_revision == result["revision"]:
        return 0
    objects = verify_objects(scene, source)
    if source.get("selected"):
        outside = {slot.material for obj in bpy.data.objects if obj.type == "MESH" and obj not in objects
                   for slot in obj.material_slots if slot.material}
    else:
        outside = set()
    materials = identifiers(bpy.data.materials, MATERIAL, False)
    bindings = {binding["index"]: binding for binding in source["materials"]}
    chosen = set()
    jobs = []
    for atlas in result["atlases"]:
        index, uv_index = atlas["material_index"], atlas["uv_index"]
        binding = bindings.get(index)
        token = protocol.checked_id(atlas["material_id"])
        if token in chosen or binding is None or binding["id"] != token or token not in materials:
            raise ValueError("Correspondance de matériau ambiguë. La livrée n’a pas été appliquée")
        chosen.add(token)
        names = {item["index"]: item["name"] for item in binding["uvs"]}
        uv_name = names.get(uv_index)
        material = materials[token]
        if material in outside:
            raise ValueError(f"{material.name} est partagé avec des objets hors sélection. "
                             "Envoyez ces objets aussi ou utilisez un matériau distinct")
        if not uv_name or material.library or any(
                uv_name not in obj.data.uv_layers for obj in objects
                if any(slot.material == material for slot in obj.material_slots)):
            raise ValueError(f"Carte UV ou matériau non éditable · {material.name}")
        target = protocol.checked_asset(root, atlas["file"], atlas["sha256"], "texture", "png")
        existing = overlay_node(material, token)
        if existing and existing.image and existing.get(HASH) == atlas["sha256"] and existing.get(UV) == uv_name:
            continue
        jobs.append((material, token, uv_name, target, atlas["sha256"], existing))

    prepared = []
    for material, token, uv_name, target, digest, node in jobs:
        image = next((im for im in bpy.data.images if im.get(HASH) == digest and im.packed_file), None)
        if image is None:
            image = bpy.data.images.load(str(target), check_existing=False)
            image.name = "ODL · " + material.name
            image.pack()
            image[HASH] = digest
        prepared.append((material, token, uv_name, image, digest, node))

    manual = []
    for material, token, uv_name, image, digest, node in prepared:
        if node is None:
            node, connected = add_overlay(material, token, uv_name)
            if not connected:
                manual.append(material.name)
        else:
            maps = [n for n in material.node_tree.nodes if n.get(OVERLAY) == token and n.get(ROLE) == "uv"]
            if len(maps) == 1 and maps[0].type == "UVMAP":
                maps[0].uv_map = uv_name
        node.image = image
        node[HASH] = digest
        node[UV] = uv_name
    settings.last_revision = result["revision"]
    settings.project_id = protocol.checked_id(result["project"])
    settings.status = f"{len(prepared)} texture(s) modifiée(s)"
    if manual:
        settings.status += " · raccordement manuel : " + ", ".join(manual)
    return len(prepared)


def import_decorated(scene):
    root, _, result = current_result(scene.odl_connect)
    model = result.get("decorated")
    if not model:
        raise ValueError("Aucun GLB décoré publié par ODL")
    target = protocol.checked_asset(root, model["file"], model["sha256"], "decorated", "glb")
    previous_objects = set(bpy.data.objects)
    previous_materials = set(bpy.data.materials)
    if "FINISHED" not in bpy.ops.import_scene.gltf(filepath=str(target)):
        raise ValueError("Import GLB interrompu dans Blender")
    for data, key in [(obj, OBJECT) for obj in bpy.data.objects if obj not in previous_objects] + [
            (mat, MATERIAL) for mat in bpy.data.materials if mat not in previous_materials]:
        if key in data:
            del data[key]
