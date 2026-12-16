"""Contrôle ponctuel de l'ordre des faces et de la clé de corrections du lot 002."""
import hashlib
import json
import sys
from pathlib import Path
import bpy
import numpy as np
here=Path(__file__).resolve().parent
sys.path.insert(0,str(here))
from scene import load_gt,GLB,ROOT,Atlas
sys.path.insert(0,str(ROOT/'lot002'))
import atelier as old
bpy.ops.object.select_all(action='SELECT')
bpy.ops.object.delete()
bpy.ops.import_scene.gltf(filepath=str(GLB))
body=bpy.data.objects['Body']
old.lab.body=body
body.active_material_index=body.data.materials.find('AutoMesh benchmark paint')
b,occ,ids=old.read_mesh()
s,others,digest=load_gt()
key=lambda surface: hashlib.sha256(surface.xyz.tobytes()+surface.uv.tobytes()).hexdigest()
original=json.loads((ROOT/'lot002/preuves/carte.json').read_text())
assert np.array_equal(b.xyz,s.xyz) and np.array_equal(b.uv,s.uv) and ids==original['faces_body']
atlas=Atlas(s,512)
assert np.array_equal(atlas.islands,original['ilots']) and len(atlas.records)==len(original['raccords'])
for r,ref in zip(atlas.records,original['raccords']):
    assert all(r.get(key)==ref.get(key) for key in ('a','b','type','etat','ambigu','inverse'))
report=dict(glb=digest,empreinte_002=key(b),empreinte_autonome=key(s),positions_uv_ordre_identiques=True,
            enregistrements_graphe_identiques=len(atlas.records),
            triangles_occultants_blender=len(occ),triangles_occultants_glb=len(others),
            occultants_glb_aire_nulle=int((np.linalg.norm(np.cross(others[:,1]-others[:,0],others[:,2]-others[:,0]),axis=1)==0).sum()))
(here/'preuves/equivalence-blender.json').write_text(json.dumps(report,indent=2))

