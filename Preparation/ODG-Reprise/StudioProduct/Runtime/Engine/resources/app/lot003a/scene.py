"""Adaptateur du GLB GT de référence, en lecture seule. Repère monde Blender Z haut."""
import hashlib
import json
import struct
import sys
from pathlib import Path
import numpy as np

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
sys.path.insert(0, str(ROOT / "lot002"))
from moteur import Surface, Atlas, lips
from projection import pattern, project
from essais import P, UV

MOTIFS = ("ligne", "courbe", "bande", "damier", "logo", "panneaux")
GLB = ROOT.parents[2] / "Parc-local/reference-atlas.glb"


def load_gt(path=GLB, paint=18, channel="TEXCOORD_0", nodes=None):
    raw = Path(path).read_bytes()
    if raw[:4] != b'glTF' or struct.unpack_from('<I', raw, 4)[0] != 2:
        raise ValueError("GLB 2.0 attendu")
    length = struct.unpack_from('<I', raw, 12)[0]
    doc = json.loads(raw[20:20+length])
    data = memoryview(raw)[28+length:]

    def accessor(i):
        a = doc["accessors"][i]
        view = doc["bufferViews"][a["bufferView"]]
        dtype = np.dtype({5121:'u1',5123:'<u2',5125:'<u4',5126:'<f4'}[a["componentType"]])
        cols = {"SCALAR":1,"VEC3":3,"VEC2":2}[a["type"]]
        return np.ndarray((a["count"],cols), dtype, data, view.get("byteOffset",0)+a.get("byteOffset",0),
                          (view.get("byteStride",cols*dtype.itemsize), dtype.itemsize))

    xyz, uv, panels, others = [], [], [], []
    def visit(i,parent):
        node=doc["nodes"][i]
        x,y,z,w=node.get("rotation",[0,0,0,1])
        rot=np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],
                      [2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],
                      [2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
        local=np.eye(4)
        local[:3,:3]=rot*node.get("scale",[1,1,1])
        local[:3,3]=node.get("translation",[0,0,0])
        world=parent@(np.array(node["matrix"]).reshape(4,4).T if "matrix" in node else local)
        if "mesh" in node:
            for prim in doc["meshes"][node["mesh"]]["primitives"]:
                if prim.get("mode",4)!=4:
                    raise ValueError("Triangles requis")
                idx=accessor(prim["indices"]).reshape(-1,3)
                pts=accessor(prim["attributes"]["POSITION"])@world[:3,:3].T+world[:3,3]
                pts=pts[:,[0,2,1]]*[1,-1,1]
                if (nodes is None or node["name"] in nodes) and prim.get("material")==paint and (Path(path)!=GLB or node["name"]=="Body"):
                    coords=accessor(prim["attributes"][channel])[idx].copy()
                    coords[:,:,1]=1-coords[:,:,1]
                    uv.extend(coords)
                    xyz.extend(pts[idx])
                    panels.extend([node["name"]]*len(idx))
                else:
                    others.extend(pts[idx])
        for child in node.get("children",[]):
            visit(child,world)
    for i in doc["scenes"][doc.get("scene",0)]["nodes"]:
        visit(i,np.eye(4))
    return Surface(xyz,uv,panels),np.array(others),hashlib.sha256(raw).hexdigest()


def model(synthetic=False, edits=None, path=GLB):
    if synthetic:
        # Deux panneaux homologues, et un petit occultant au-dessus du premier.
        s=Surface(P.copy(),UV.copy(),['gauche','droite'])
        others=P[:1]*.25+[.2,.15,.1]
        digest=hashlib.sha256(s.xyz.tobytes()+s.uv.tobytes()).hexdigest()
    else:
        s,others,digest=load_gt(path)
    atlas=Atlas(s,512)
    if synthetic:
        atlas.correct(next(i for i,r in enumerate(atlas.records) if r['type']=='panneaux'),True)
    if edits:
        decisions=json.loads(Path(edits).read_text(encoding='utf-8'))
        key=hashlib.sha256(s.xyz.tobytes()+s.uv.tobytes()).hexdigest()
        if decisions['empreinte']!=key:
            raise ValueError("Décisions étrangères au couple maillage-atlas")
        for idx,accept in decisions['operations']:
            atlas.correct(idx,accept)
    # Même règle de sélection que dans atelier.setup du lot 002.
    labels,counts=np.unique(atlas.parts,return_counts=True)
    sizes=dict(zip(labels,counts))
    pairs=[r for r in atlas.records if r['type']=='couture' and r['etat']=='vert'
           and min(atlas.normal[r[k]//3,2] for k in ('a','b'))>.3]
    seed=max(pairs,key=lambda r:(sizes[atlas.parts[r['a']//3]],np.linalg.norm(np.diff(lips(s.xyz,r['a']),axis=0))))['a']//3 if pairs else 0
    return atlas,others,seed,digest

