# SPDX-License-Identifier: GPL-3.0-or-later
"""Read only pinned local AC profiles. Never pass an installation path to a writer."""
import hashlib
import io
import json
from pathlib import Path
import sys
import numpy as np
from PIL import Image

def require(test, reason):
    if not test:
        raise ValueError(reason)

def read_asset(root, relative, expected):
    path = (root / relative).resolve(strict=True)
    require(path.is_relative_to(root) and path.is_file() and path.stat().st_size <= 256*1024**2, 'source')
    data = path.read_bytes()
    require(hashlib.sha256(data).hexdigest() == expected, 'SHA-256: ' + path.name)
    return data

def convert_car(request, folder):
    app = Path(__file__).resolve().parent
    sys.path[:0] = [str(app), str(app/'Engine/resources/app/outils/src')]
    from acgltf import convert, kn5
    import vehicle_uv
    root = Path(request['folder']).resolve(strict=True)
    require(not folder.is_relative_to(root), 'destination')
    stage = folder/'build'
    stage.mkdir()
    raw = read_asset(root, request['file'], request['sha'])
    require(raw.startswith(b'sc6969') and kn5.ENC_MARKER not in raw, 'KN5')
    # Parse the exact bytes that were checked. No game code or skin scripts.
    src = stage/'source.kn5'
    src.write_bytes(raw)
    del raw
    skin = stage/'skin'
    skin.mkdir()
    for item in request['skin']:
        data = read_asset(root, item['file'], item['sha'])
        (skin/Path(item['file']).name).write_bytes(data)
    refs = []
    def select(model):
        require(not model.encrypted, 'KN5')
        excluded = set(request['exclude'])
        seen = set()
        def retain(node):
            if node.name in excluded:
                seen.add(node.name)
                return False
            node.children = [child for child in node.children if retain(child)]
            if node.type != kn5.DUMMY and node.idx:
                require(0 <= node.material < len(model.materials), node.name)
                refs.append((node, model.materials[node.material]['name'],
                    [np.asarray(v,'<f4') for v in (node.pos,node.nrm,node.uv)],np.asarray(node.idx,'<u4')))
            return True
        retain(model.root)
        require(seen == excluded and refs, 'scope')
        used = sorted({n.material for n,*_ in refs})
        model.materials = [model.materials[i] for i in used]
        for n,*_ in refs:
            n.material = used.index(n.material)
        mat, = [m for m in model.materials if m['name'] == request['material']]
        diffuse = mat['textures']['txDiffuse']
        require(diffuse.lower() == request['diffuse'].lower(), 'txDiffuse')
        blob = next((p.read_bytes() for p in skin.iterdir() if p.name.lower()==diffuse.lower()), None)
        if blob is None:
            blob, = [b for name,_,b in model.textures if name.lower()==diffuse.lower()]
        require(hashlib.sha256(blob).hexdigest()==request['atlas'], 'atlas')
    convert.convert([dict(file=str(src),pos=[0.]*3,rot=[0.]*3)],str(stage),'preview',
                    False,True,None,skin=str(skin),glb=True,source_filter=select)
    path = stage/'preview.glb'
    d,b = vehicle_uv.load(path)
    require(len(d['meshes']) == len(refs), 'meshes')
    def array(i):
        a = d['accessors'][i]
        v = d['bufferViews'][a['bufferView']]
        n = a['count'] * {'VEC3':3,'VEC2':2,'SCALAR':1}[a['type']]
        return np.frombuffer(b,{5126:'<f4',5123:'<u2',5125:'<u4'}[a['componentType']],n,
                             v.get('byteOffset',0)+a.get('byteOffset',0))
    for mesh,(node,material,attrs,idx) in zip(d['meshes'],refs):
        prim, = mesh['primitives']
        require(mesh['name']==node.name and d['materials'][prim['material']]['name']==material, 'material')
        for key,expected in zip(('POSITION','NORMAL','TEXCOORD_0'),attrs):
            require(np.array_equal(array(prim['attributes'][key]),expected.ravel()), key)
        require(np.array_equal(array(prim['indices']),idx), 'indices')
    slot, = [i for i,m in enumerate(d['materials']) if m['name']==request['material']]
    if request['paint']:
        item=request['paint']
        data=read_asset(root,item['file'],item['sha'])
        with Image.open(io.BytesIO(data)) as img, io.BytesIO() as buf:
            require(img.size==(request['size'],)*2,'DDS')
            img.convert('RGB').save(buf,'PNG')
            pbr=d['materials'][slot]['pbrMetallicRoughness']
            mapping=pbr['baseColorTexture']
            tex=d['textures'][mapping['index']]
            d['images'].append(dict(uri=vehicle_uv.uri(buf.getvalue(),'image/png')))
            mapping['index']=len(d['textures'])
            d['textures'].append(dict(tex,source=len(d['images'])-1))
            pbr['baseColorFactor']=[1,1,1,1]
    result=folder/'assets'
    result.mkdir()
    model=result/'model.glb'
    if request['paint']:
        model.write_bytes(vehicle_uv.pack(d,b))
    else:
        path.rename(model)
    profile=dict(mesh=model.name,material=request['material'],channel='TEXCOORD_0',slot=slot,
                 triangles=sum(len(x[-1])//3 for x in refs),meshes=len(refs),materials=len(d['materials']))
    (result/'profile.json').write_text(json.dumps(profile),encoding='utf8')

if __name__ == '__main__':
    source = Path(sys.argv[1]).resolve(strict=True)
    convert_car(json.loads(source.read_text(encoding='utf-8-sig')), source.parent)
