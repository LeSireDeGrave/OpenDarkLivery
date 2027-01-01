"""Contrôles locaux sans modèle tiers. Utiliser Python avec Pillow et NumPy."""
import json
import runpy
import tempfile
from pathlib import Path

import numpy as np
from PIL import Image

api = runpy.run_path(str(Path(__file__).resolve().parents[2] /
                        'Preparation/ODG-Reprise/StudioProduct/vehicle_uv.py'))
with tempfile.TemporaryDirectory() as tmp:
    root = Path(tmp)
    a = np.array([[0., 0.], [1., 0.], [0., 1.]])
    assert api['raster'](root, [(1,a), (2,1-a)], (64,32)) == (True,False)
    assert api['raster'](root, [(1,a), (2,a+.2)], (64,32)) == (True,True)
    Image.new('RGBA',(64,32),(20,30,40,120)).save(root/'t.png')
    (root/'a.mtl').write_text('newmtl body\nmap_Kd -s 0.5 1 -o 0.1 0 -clamp on t.png\n')
    source = root/'a.obj'
    source.write_text('mtllib a.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0\nvt 0 1\nvt 1 1\nvt 0 0\nusemtl body\nf 1/1 2/2 3/3\n')
    d,b = api['load'](source)
    assert d['samplers'][0]['wrapS']==33071
    assert api['analyse'](d,b,root,None)['Dimensions']==[64,32]
    i = d['meshes'][0]['primitives'][0]['attributes']['TEXCOORD_0']
    d['buffers'].append(dict(uri=api['uri'](bytes([1,2])),byteLength=2))
    d['bufferViews'].append(dict(buffer=len(d['buffers'])-1,byteLength=2))
    acc = d['accessors'][i]
    acc['sparse'] = dict(count=2,indices=dict(bufferView=len(d['bufferViews'])-1,componentType=5121),
                         values=dict(bufferView=acc.pop('bufferView'),byteOffset=8))
    assert api['analyse'](d,b,root,None)['Ready']
    for name in ('KHR_draco_mesh_compression','EXT_meshopt_compression','KHR_texture_basisu'):
        d['extensionsRequired']=[name]
        file = root/'bad.gltf'
        file.write_text(json.dumps(d))
        try:
            api['load'](file)
        except ValueError as error:
            assert name in str(error)
        else:
            raise AssertionError(name)
print('OK')
