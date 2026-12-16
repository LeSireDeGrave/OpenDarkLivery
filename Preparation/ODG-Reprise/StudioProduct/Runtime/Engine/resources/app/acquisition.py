"""Contrat indépendant de Blender pour identifier et acquérir une géométrie locale."""
from dataclasses import dataclass
from pathlib import Path
import hashlib
import json
import sys
import time

ROOT = Path(__file__).resolve().parent
REV = '9ab1438113c0a1c655ba44f99ace1b048a2d3bb5'
CAR_ID = 'snp_zhonghua_zidantou_wangan_spec'
SKIN = 'AUTOMATIONRED'
STEAM = Path('C:/Program Files (x86)/Steam/steamapps/common')
SOURCE = STEAM / 'assettocorsa/content/cars' / CAR_ID
OUTPUT = ROOT / 'preuves'

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def save(path, data):
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding='utf-8')

@dataclass(frozen=True)
class Acquisition:
    simulator: str
    vehicle: str
    mesh: Path
    atlas_diffus: Path
    material: str
    channel: int
    provenance: Path

class MissingSource(Exception):
    pass

@dataclass(frozen=True)
class PendingAdapter:
    simulator: str
    dependency: str

    def acquire(self, vehicle, output):
        raise MissingSource(f'{self.simulator} / {vehicle} : {self.dependency}')

class AssettoCorsa:
    simulator = 'ac'
    def acquire(self, vehicle, output, source=SOURCE):
        if vehicle != CAR_ID:
            raise MissingSource('Aucun profil de source qualifié pour ce véhicule AC')
        from PIL import Image
        import io
        import numpy as np
        import struct
        sys.path.insert(0,str(ROOT/'outils/src'))
        from acgltf import convert, kn5
        from time import process_time, perf_counter
        started, cpu = perf_counter(),process_time()
        file=source/'zhonghua.kn5'
        skin=source/'skins'/SKIN
        expected={file:'915e2abd385aa10413eb719dd0d862f43208ab39fa35b3761b85a3f788e49a4e',
                  source/'ui/ui_car.json':'2e43fd10f3c0834070bebacddd6263b775926f9e8dfef8d23ebdd8c863701b5a',
                  skin/'metal_detail.dds':'f11ebe2da8b870ef36cc8a331928ebd4d144308ed3d6826d6567c1a6615f792b'}
        if any(not p.is_file() or digest(p)!=h for p,h in expected.items()):
            raise MissingSource('Révision ou source différente du manifeste qualifié')
        output.mkdir(parents=True,exist_ok=True)
        reference={}
        info={'jeu':'ac','vehicule':vehicle,'livree':SKIN,'convertisseur':REV,
              'licence':'CC BY-NC 4.0','source_auteur':'https://www.overtake.gg/downloads/1994-zhonghua-zidantou-chb6401ta.44059/',
              'source_sha256':{str(k):v for k,v in expected.items()}}
        def exterior(model):
            # Exclusion en mémoire AVANT la conversion. Aucun son, script de voiture ou animation.
            excluded=[]
            selected=[]
            def keep(node):
                node.children=[child for child in node.children if keep(child)]
                if node.type==kn5.DUMMY:
                    return bool(node.children)
                if 'WIPER' in node.name.upper():
                    excluded.append(node.name)
                    return False
                selected.append(node)
                return True
            if not keep(model.root):
                raise ValueError('Aucune géométrie')
            used=sorted({n.material for n in selected})
            model.materials=[model.materials[i] for i in used]
            for n in selected:
                n.material=used.index(n.material)
                # Empreintes du contenu géométrique AVANT émission glTF.
                reference[n.name]={'POSITION':np.asarray(n.pos,'<f4'),'TEXCOORD_0':np.asarray(n.uv,'<f4'),
                                   'indices':np.asarray(n.idx,'<u4'),'mat':model.materials[n.material]['name']}
            info['exclusions']=excluded
            info['materiaux_source']=model.materials
            for name,_,raw in model.textures:
                if name.casefold()=='body_d.dds':
                    (output/'BODY_D-source.dds').write_bytes(raw)
                    Image.open(io.BytesIO(raw)).convert('RGBA').save(output/'BODY_D-source.png')
        convert.convert([dict(file=str(file),pos=[0.,0.,0.],rot=[0.,0.,0.])],
                        str(output),'Zhonghua',False,False,None,skin=str(skin),glb=True,source_filter=exterior)
        model=output/'Zhonghua.glb'
        # Vérifier les attributs natifs contre les accesseurs réellement écrits.
        raw=model.read_bytes()
        length=struct.unpack_from('<I',raw,12)[0]
        doc=json.loads(raw[20:20+length])
        binary=raw[28+length:]
        def read(i):
            a=doc['accessors'][i]; b=doc['bufferViews'][a['bufferView']]
            dt={5126:'<f4',5125:'<u4',5123:'<u2'}[a['componentType']]
            return np.frombuffer(binary,dt,count=a['count']*{'VEC3':3,'VEC2':2,'SCALAR':1}[a['type']],
                                 offset=b.get('byteOffset',0)+a.get('byteOffset',0))
        triangles=0
        for mesh in doc['meshes']:
            primitive=mesh['primitives'][0]; ref=reference[mesh['name']]
            for attr in ['POSITION','TEXCOORD_0','indices']:
                i=primitive['indices'] if attr=='indices' else primitive['attributes'][attr]
                if not np.array_equal(ref[attr].ravel(), read(i)):
                    raise ValueError(f'{mesh["name"]} : divergence {attr}')
            assert ref['mat']==doc['materials'][primitive['material']]['name']
            triangles+=ref['indices'].size//3
        info.update(meshes_importes=len(doc['meshes']),triangles=triangles,positions_uv_indices_divergents=0,
                    omissions_convertisseur=sorted(set(reference)-{m['name'] for m in doc['meshes']}),
                    materiaux_gltf=len(doc['materials']),glb_sha256=digest(model),
                    body_sha256=digest(output/'BODY_D-source.dds'),
                    cpu_s=process_time()-cpu,mural_s=perf_counter()-started)
        assert all(digest(k)==v for k,v in expected.items())
        save(output/'acquisition.json',info)
        return Acquisition(self.simulator,vehicle,model,output/'BODY_D-source.png','EXT_BODY',0,output/'acquisition.json')

# Chaque entrée est un adaptateur distinct. Seul AC possède une acquisition qualifiée.
ADAPTERS={'ac':AssettoCorsa()}
for key,dependency in {
    'acc':'source de carrosserie ACC et canal de peinture autorisés',
    'acevo':'échantillon auteur et atlas de la révision EVO',
    'acr':'source ou interface autorisée pour la 306 II Maxi Kit Car 1997',
    'ams2':'source Reiza ou moddeur et atlas de la même voiture',
    'lmu':'source autorisée, canal WCCarbody et gabarit de même version',
    'rf2':'paire d’un mod auteur rFactor 2 avec autorisation vérifiable',
    'pmr':'échantillon auteur PMR avec géométrie, canal et template correspondants'
}.items():
    ADAPTERS[key]=PendingAdapter(key,dependency)

if __name__=='__main__':
    import re
    layouts={'ac':('244210','assettocorsa'),'acc':('805550','ACC'),'acevo':('3058630','Assetto Corsa EVO'),
             'acr':('3917090','Assetto Corsa Rally'),'ams2':('1066890','Automobilista 2'),
             'lmu':('2399420','Le Mans Ultimate'),'rf2':('365960','rFactor 2'),'pmr':('299970','Project Motor Racing')}
    inventory={}
    for key,adapter in ADAPTERS.items():
        appid,folder=layouts[key]
        manifest=STEAM.parent/f'appmanifest_{appid}.acf'
        vdf=manifest.read_text(encoding='utf-8') if manifest.exists() else ''
        build=re.search(r'"buildid"\s+"(\d+)"',vdf)
        installed=re.search(r'"installdir"\s+"([^"]+)"',vdf)
        path=STEAM/(installed[1] if installed else folder)
        inventory[key]=dict(dossier_present=path.is_dir(),manifest_app=appid,build=build[1] if build else None,
                            etat='profil local' if key=='ac' else 'source qualifiée manquante')
        if key!='ac':
            try: adapter.acquire('test',OUTPUT)
            except MissingSource: continue
            raise AssertionError(key)
    print(ADAPTERS['ac'].acquire(CAR_ID,OUTPUT))
    save(OUTPUT/'simulateurs.json',inventory)

