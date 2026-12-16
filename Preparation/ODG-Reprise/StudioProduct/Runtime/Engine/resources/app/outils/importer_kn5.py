"""Import local des surfaces de peinture KN5 autorisées. Le profil désigne une révision et un matériau."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import shutil
import struct
import sys
import uuid
import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent
sys.path.insert(0,str(ROOT/'src'))
from acgltf import convert, kn5

def sha(data):
    return hashlib.sha256(data).hexdigest()

def child(root, relative):
    path=(root/relative).resolve()
    if not path.is_relative_to(root) or path==root:
        raise ValueError(f'Chemin hors du profil : {relative}')
    return path

def verify(glb, refs, material):
    raw=glb.read_bytes()
    size=struct.unpack_from('<I',raw,12)[0]
    doc=json.loads(raw[20:20+size])
    binary=raw[28+size:]
    seen=set()
    for mesh in doc['meshes']:
        name=mesh['name']
        if name in seen or len(mesh['primitives'])!=1: raise ValueError(name)
        seen.add(name)
        prim=mesh['primitives'][0]
        if doc['materials'][prim['material']]['name']!=material:raise ValueError(name)
        for key,orig in refs[name].items():
            idx=prim['indices'] if key=='indices' else prim['attributes'][key]
            acc=doc['accessors'][idx]
            view=doc['bufferViews'][acc['bufferView']]
            dtype={5126:'<f4',5123:'<u2',5125:'<u4'}[acc['componentType']]
            width={'VEC3':3,'VEC2':2,'SCALAR':1}[acc['type']]
            actual=np.frombuffer(binary,dtype,acc['count']*width,view.get('byteOffset',0)+acc.get('byteOffset',0))
            if not np.array_equal(actual,orig.ravel()): raise ValueError(f'{name} / {key}')
    if seen!=set(refs):raise ValueError('Inventaire des objets divergent')

def acquire(profile, source, output):
    p=json.loads(profile.read_text(encoding='utf-8-sig'))
    if p.get('usage')!='atelier-local' or not all(p.get(k) for k in ('auteur','licence','source_droits','materiau','diffuse')):
        raise ValueError('Provenance ou périmètre manquant')
    source=source.resolve()
    output=output.resolve()
    if output.exists() or output.is_relative_to(source):raise FileExistsError(output)
    file=child(source,p['kn5'])
    data=file.read_bytes()
    if sha(data)!=p['kn5_sha256']:raise ValueError('Révision KN5 inattendue')
    if not data.startswith(b'sc6969') or kn5.ENC_MARKER in data:raise ValueError('KN5 clair requis')
    del data
    output.parent.mkdir(parents=True,exist_ok=True)
    stage=output.with_name(output.name+'.'+uuid.uuid4().hex)
    stage.mkdir()
    refs={}
    stats={}
    def restrict(model):
        (index,)= [i for i,m in enumerate(model.materials) if m['name']==p['materiau']]
        mat=model.materials[index]
        diffuse=mat['textures']['txDiffuse']
        if diffuse.casefold()!=p['diffuse'].casefold() or Path(diffuse).name!=diffuse:raise ValueError('Liaison txDiffuse divergente')
        def keep(n):
            n.children=[c for c in n.children if keep(c)]
            if n.type==kn5.DUMMY:return bool(n.children)
            if n.material!=index or n.name in p.get('exclusions',[]):
                n.type=kn5.DUMMY
                return bool(n.children)
            if n.name in refs or n.type!=kn5.MESH:raise ValueError(f'Objet ambigu ou déformable : {n.name}')
            n.material=0
            refs[n.name]={'POSITION':np.asarray(n.pos,'<f4'),'NORMAL':np.asarray(n.nrm,'<f4'),
                          'TEXCOORD_0':np.asarray(n.uv,'<f4'),'indices':np.asarray(n.idx,'<u4')}
            return True
        if not keep(model.root) or not refs:raise ValueError('Surface absente')
        blob,=[b for name,_,b in model.textures if name.casefold()==diffuse.casefold()]
        if p.get('skin'):
            folder=child(source,p['skin'])
            if not folder.is_dir():raise FileNotFoundError(folder)
            override=child(folder,diffuse)
            if override.is_file():blob=override.read_bytes()
        if sha(blob)!=p['atlas_sha256']:raise ValueError('Révision atlas inattendue')
        with Image.open(io.BytesIO(blob)) as img:
            img.load()
            stats['dimensions']=img.size
        (stage/'atlas.dds').write_bytes(blob)
        # Adaptateur de surfaces peintes. Les cartes indépendantes restent dans le véhicule source.
        model.materials=[dict(mat,textures={'txDiffuse':diffuse})]
        model.textures=[(diffuse,1,blob)]
    try:
        convert.convert([dict(file=str(file),pos=[0.]*3,rot=[0.]*3)],str(stage),'surface',False,True,None,glb=True,source_filter=restrict)
        verify(stage/'surface.glb',refs,p['materiau'])
        stats.update(profil=p,canal='TEXCOORD_0',surfaces=list(refs),triangles=sum(len(r['indices'])//3 for r in refs.values()),
                     differences_positions_normales_indices_uv=0,glb_sha256=sha((stage/'surface.glb').read_bytes()))
        if sha(file.read_bytes())!=p['kn5_sha256']:raise ValueError('Source modifiée pendant la lecture')
        (stage/'import.json').write_text(json.dumps(stats,ensure_ascii=False,indent=2),encoding='utf-8')
        stage.rename(output)
    finally:
        if stage.exists():shutil.rmtree(stage)
    return stats

if __name__=='__main__':
    cli=argparse.ArgumentParser(description=__doc__)
    for name in ['profil','source','sortie']:cli.add_argument(name,type=Path)
    opt=cli.parse_args()
    acquire(opt.profil,opt.source,opt.sortie)
