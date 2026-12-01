# SPDX-License-Identifier: GPL-3.0-only
"""ODL Connect, a local Blender extension for OpenDarkLivery."""

import os
from pathlib import Path
import shutil
import subprocess

import bpy
from bpy.props import BoolProperty, IntProperty, PointerProperty, StringProperty
from bpy.types import Operator, Panel, PropertyGroup
from bpy_extras.io_utils import ImportHelper

from . import bridge, protocol

_attempts = {}


class ODLConnectSettings(PropertyGroup):
    directory: StringProperty(name="Dossier local", subtype="DIR_PATH")
    executable: StringProperty(name="Exécutable ODL", subtype="FILE_PATH")
    project_path: StringProperty(name="Projet ODL associé", subtype="FILE_PATH")
    preferred_uv: StringProperty(name="UV préférés", description="Nom exact de la carte UV Blender à privilégier")
    atlas_width: IntProperty(name="Largeur d’atlas initiale", default=1024, min=1)
    atlas_height: IntProperty(name="Hauteur d’atlas initiale", default=1024, min=1)
    automatic: BoolProperty(name="Actualiser automatiquement")
    channel: StringProperty(options={"HIDDEN"})
    project_id: StringProperty(options={"HIDDEN"})
    last_revision: StringProperty(options={"HIDDEN"})
    status: StringProperty(default="Choisissez un dossier d’échange", options={"SKIP_SAVE"})


def executable(settings):
    options = [
        bpy.path.abspath(settings.executable) if settings.executable else None,
        os.environ.get("ODL_EXECUTABLE"),
        shutil.which("OpenDarkLivery.Candidate"),
        shutil.which("OpenDarkLivery"),
    ]
    for candidate in options:
        if candidate and Path(candidate).is_file():
            return str(Path(candidate).resolve())
    raise ValueError("Indiquez l’exécutable OpenDarkLivery ou ajoutez-le au PATH")


def launch(settings, *arguments):
    kwargs = {"shell": False}
    if os.name == "nt":
        kwargs["creationflags"] = subprocess.CREATE_NO_WINDOW
    subprocess.Popen([executable(settings), *arguments], **kwargs)


class ConnectOperator:
    def execute(self, context):
        settings = context.scene.odl_connect
        try:
            self.perform(context)
            self.report({"INFO"}, settings.status)
            return {"FINISHED"}
        except (OSError, ValueError, RuntimeError, TypeError, KeyError) as error:
            settings.status = str(error)
            self.report({"ERROR"}, settings.status)
            return {"CANCELLED"}


class ODL_OT_send(ConnectOperator, Operator):
    bl_idname = "odl_connect.send"
    bl_label = "Envoyer depuis Blender"
    bl_description = "Publier un GLB et son identification dans le dossier local"
    bl_options = {"REGISTER", "UNDO"}

    selected: BoolProperty(name="Objets sélectionnés", default=False)
    uv_only: BoolProperty(name="Inventaire UV", default=False)
    create: BoolProperty(name="Créer un projet ODL", default=False)

    def perform(self, context):
        settings = context.scene.odl_connect
        bridge.send(context, selected=self.selected, uv_only=self.uv_only,
                    preferred_uv=settings.preferred_uv.strip(), width=settings.atlas_width, height=settings.atlas_height)
        if self.create:
            launch(settings, "--odl-connect", str(bridge.directory(settings)))


class ODL_OT_associate(ConnectOperator, Operator, ImportHelper):
    bl_idname = "odl_connect.associate"
    bl_label = "Associer un projet ODL existant"
    bl_description = "Ouvrir un projet .odl et proposer sa liaison au modèle de ce dossier"
    filename_ext = ".odl"
    filter_glob: StringProperty(default="*.odl", options={"HIDDEN"})

    def perform(self, context):
        settings = context.scene.odl_connect
        path = Path(self.filepath).resolve()
        if path.suffix.lower() != ".odl" or not path.is_file():
            raise ValueError("Choisissez un projet .odl existant")
        source = protocol.read(bridge.directory(settings), protocol.SOURCE)
        if source["channel"] != settings.channel:
            raise ValueError("Ce dossier n’appartient pas à cette scène")
        launch(settings, "--odl-connect-associate", str(bridge.directory(settings)), str(path))
        settings.project_path = str(path)
        settings.status = "Association proposée dans OpenDarkLivery"


class ODL_OT_new_link(ConnectOperator, Operator):
    bl_idname = "odl_connect.new_link"
    bl_label = "Commencer une nouvelle liaison"
    bl_description = "Créer une liaison indépendante dans un nouveau dossier local vide"

    def perform(self, context):
        settings = context.scene.odl_connect
        root = bridge.directory(settings)
        if root.exists() and any(root.iterdir()):
            raise ValueError("Indiquez un nouveau dossier vide avant de commencer une liaison")
        settings.channel = protocol.new_id()
        settings.project_id = ""
        settings.project_path = ""
        settings.last_revision = ""
        settings.status = "Nouvelle liaison prête. Envoyez le modèle"


class ODL_OT_receive(ConnectOperator, Operator):
    bl_idname = "odl_connect.receive"
    bl_label = "Actualiser les textures"
    bl_description = "Appliquer les textures publiées aux matériaux d’origine identifiés"
    bl_options = {"REGISTER", "UNDO"}

    def perform(self, context):
        if context.mode != "OBJECT":
            raise ValueError("Passez en mode Objet pour actualiser les textures")
        bridge.receive(context.scene)


class ODL_OT_import(ConnectOperator, Operator):
    bl_idname = "odl_connect.import_decorated"
    bl_label = "Importer un nouveau modèle décoré"
    bl_description = "Créer des objets séparés à partir du GLB décoré publié par ODL"
    bl_options = {"REGISTER", "UNDO"}

    def perform(self, context):
        bridge.import_decorated(context.scene)
        context.scene.odl_connect.status = "Modèle décoré importé séparément"


class ODL_OT_open(ConnectOperator, Operator):
    bl_idname = "odl_connect.open"
    bl_label = "Ouvrir OpenDarkLivery"

    def perform(self, context):
        settings = context.scene.odl_connect
        if settings.project_path and Path(bpy.path.abspath(settings.project_path)).is_file():
            launch(settings, "--open-odl", bpy.path.abspath(settings.project_path))
        else:
            launch(settings)
        settings.status = "OpenDarkLivery lancé"


class ODL_PT_connection(Panel):
    bl_idname = "ODL_PT_connection"
    bl_label = "ODL Connect"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "ODL"

    def draw(self, context):
        settings = context.scene.odl_connect
        panel = self.layout
        panel.prop(settings, "directory")
        panel.prop(settings, "executable")
        panel.prop(settings, "preferred_uv")
        panel.prop(settings, "atlas_width")
        panel.prop(settings, "atlas_height")
        send = panel.column(align=True)
        send.operator("odl_connect.send", text="Envoyer le modèle vers ODL", icon="EXPORT")
        send.operator("odl_connect.send", text="Envoyer les objets sélectionnés").selected = True
        send.operator("odl_connect.send", text="Envoyer les cartes UV").uv_only = True
        send.operator("odl_connect.send", text="Créer un projet ODL").create = True
        panel.operator("odl_connect.associate")
        receive = panel.column(align=True)
        receive.label(text="Récupérer la livrée")
        receive.operator("odl_connect.receive", icon="FILE_REFRESH")
        receive.operator("odl_connect.import_decorated", icon="IMPORT")
        receive.prop(settings, "automatic")
        panel.operator("odl_connect.open")
        info = panel.box()
        info.label(text="Liaison locale · protocole 1")
        info.label(text=settings.status)
        if settings.channel:
            info.label(text=settings.channel)
            info.operator("odl_connect.new_link")


def _poll():
    scene = bpy.context.scene
    if scene is None or bpy.context.mode != "OBJECT":
        return 2.0
    settings = scene.odl_connect
    key = scene.as_pointer()
    if not settings.automatic:
        _attempts.pop(key, None)
        return 2.0
    try:
        path = bridge.directory(settings) / protocol.RESULT
        observed = path.stat()
        marker = (path, observed.st_mtime_ns, observed.st_size, settings.channel)
        if _attempts.get(key) != marker:
            _attempts[key] = marker
            bridge.receive(scene, automatic=True)
    except FileNotFoundError:
        settings.status = "En attente d’une publication ODL"
    except (OSError, ValueError, RuntimeError, TypeError, KeyError) as error:
        settings.status = str(error)
    return 2.0


classes = (
    ODLConnectSettings, ODL_OT_send, ODL_OT_associate, ODL_OT_new_link, ODL_OT_receive, ODL_OT_import,
    ODL_OT_open, ODL_PT_connection,
)


def register():
    for cls in classes:
        bpy.utils.register_class(cls)
    bpy.types.Scene.odl_connect = PointerProperty(type=ODLConnectSettings)
    bpy.app.timers.register(_poll, persistent=True)


def unregister():
    if bpy.app.timers.is_registered(_poll):
        bpy.app.timers.unregister(_poll)
    _attempts.clear()
    del bpy.types.Scene.odl_connect
    for cls in reversed(classes):
        bpy.utils.unregister_class(cls)
