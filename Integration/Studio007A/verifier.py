"""Contrôle hors processus du dossier de livraison 007A."""
import io,json,sys,hashlib,struct,zipfile,subprocess,base64
import xml.etree.ElementTree as ET
from pathlib import Path
import numpy as np
from PIL import Image

lab,work=map(Path,sys.argv[1:3])
repo=Path(__file__).resolve().parents[2]
src=lab/'candidate-006b2/Application/resources/app'
out=work/'art/bin/OpenDarkLivery.Candidate/Integration007A/net10.0'
proof=work/'preuves'
engine=out/'Engine/resources/app'
pack=out/'Parc-local'
def sha(b):return hashlib.sha256(b).hexdigest()
def digest(p):return sha(p.read_bytes())
def read(p):return json.loads(p.read_bytes())
def geometry(path,material):
    raw=path.read_bytes()
    size=struct.unpack_from('<I',raw,12)[0]
    scene=json.loads(raw[20:20+size])
    start=size+28
    fields={}
    def attribute(index):
        a=scene['accessors'][index]
        v=scene['bufferViews'][a['bufferView']]
        assert not a.get('byteOffset') and not v.get('byteStride') and v['buffer']==0
        offset=start+v.get('byteOffset',0)
        return [a['count'],a['componentType'],a['type'],sha(raw[offset:offset+v['byteLength']])]
    def visit(i,parents):
        node=scene['nodes'][i]
        transform={k:node[k] for k in ('matrix','scale','rotation','translation') if k in node}
        chain=parents+[transform] if transform else parents
        for child in node.get('children',[]):visit(child,chain)
        if 'mesh' not in node:return
        mesh=scene['meshes'][node['mesh']]
        for p in mesh['primitives']:
            if scene['materials'][p['material']]['name']!=material:continue
            assert mesh['name'] not in fields
            fields[mesh['name']]=dict(indices=attribute(p['indices']),transforms=chain,
                **{k:attribute(p['attributes'][k]) for k in ['POSITION','NORMAL','TEXCOORD_0','TANGENT']})
    for i in scene['scenes'][scene.get('scene',0)]['nodes']:visit(i,[])
    assert fields
    return fields
def same(a,b):
    h=digest(a)
    assert h==digest(b),a.name
    return h
def suite(name):
    t=ET.parse(work/'tests'/(name+'.trx'))
    rows=t.findall('.//{*}UnitTestResult')
    return {r.get('testName'):r.get('outcome') for r in rows}
assert __debug__
before=suite('reference')
retry=suite('reference-corrigee')
assert set(retry)=={k for k,v in before.items() if v!='Passed'}
before.update(retry)
after=suite('integration-007A')
assert before==after and len(after)==568 and set(after.values())=={'Passed'}
extra=suite('controle-20261216-194724-complements')
assert len(extra)==9 and set(extra.values())=={'Passed'} and not set(after).intersection(extra)
release=work.parents[1]/'bin/OpenDarkLivery.Candidate/Release/net10.0/OpenDarkLivery.Candidate.dll'
assert digest(release)=='89a75c1299649cd1b3142553d505839467e3ef58f906df52b31f71b5be4ad9d9'
candidate=out/'OpenDarkLivery.Candidate.dll'
dll=same(candidate,work/'art/bin/qualification/Integration007A/net10.0'/candidate.name)
assert same(candidate,work/'art/complements'/candidate.name)==dll
assert dll!=digest(release)
versions=read(src/'package.json')['version']
assert versions=='0.6.3'
proofs=read(proof/'mesures.json')
assert 'erreur' not in proofs and proofs['peugeot2D']
archive=read(src.parents[2]/'preuves/sources.json')
catalogue=read(engine/'catalogue.json')
assert set(catalogue)=={'zhonghua','formula'}
report=dict(lot='ODL-STUDIO-3D-INTEGRATION-007A',reference=versions,
    release=digest(release),candidate=dll,tests=dict(reference=len(before),reprises=sorted(retry),succes=len(after),complements=sorted(extra)),
    moteurs={},vehicules={},captures={})
for f in ['lot003a/cpu.dll','lot003a/seams.py','lot003a/engine.py','lot003a/scene.py','lot003a/opencl.py',
          'lot003b/studio.py','lot003b/projectors.py','lot003b/build/perspective.dll','lot002/protection.py','service.py','native_dds.py','acquisition.py']:
    report['moteurs'][f]=same(src/f,engine/f)
for f in ['cpu.c','projection.cl']:report['moteurs'][f]=same(lab/'lot003a'/f,engine/'lot003a'/f)
for f in ['LICENSE','src/acgltf/__init__.py','src/acgltf/convert.py','src/acgltf/kn5.py']:
    report['moteurs'][f]=same(lab/'mesh-solution-001/outils'/f,engine/'outils'/f)
adapter=(lab/'mesh-solution-002/importer_kn5.py').read_text('utf8')
assert (engine/'outils/importer_kn5.py').read_text('utf8')==adapter.replace("ROOT.parent/'mesh-solution-001/outils/src'","ROOT/'src'")
for f in ['materiaux.js','three/build/three.module.js','three/build/three.core.js','studio.exr','courtyard.exr']:
    report['moteurs'][f]=same(src/'web'/f,pack/f)
shots=['accueil','peugeot-306']
for key,entry in catalogue.items():
    p=entry['profile']
    d=proofs[key]
    r=read(proof/(key+'-projection.json'))
    assert p==archive[key]['profil'] and entry['triangles']==d['scene']['triangles']
    assert p['sha']==r['Mesh']==same(pack/p['mesh'],src.parents[2]/'Parc-local'/p['mesh'])
    assert p['atlas']==r['Atlas']==same(pack/p['texture'],src.parents[2]/'Parc-local'/p['texture'])
    native=work/'acquisition'/key
    imp=read(native/'import.json')
    assert imp['differences_positions_normales_indices_uv']==0 and imp['canal']==p['channel']
    assert imp['triangles']==entry['triangles'] and imp['profil']['materiau']==p['material']
    assert imp['glb_sha256']==digest(native/'surface.glb') and digest(native/'atlas.dds')==p['atlas']
    surfaces=geometry(native/'surface.glb',p['material'])
    assert surfaces==geometry(pack/p['mesh'],p['material'])
    assert sum(a['indices'][0] for a in surfaces.values())==entry['triangles']*3
    assert d['reference']['sha']==archive[key]['dds']==digest(src.parents[2]/'preuves'/('Sources-'+key+'.dds'))
    assert d['reference']['pixels']==archive[key]['composite']
    assert d['first']['Face']==d['back']['Face'] and d['distance']<.0005
    assert d['checks']['different']==0 and d['undo'] and d['redo'] and d['rebuild'] and d['undoRebuild']
    assert d['original']['pixels']==entry['pixels']
    for state in ['original','paint','projection']:
        assert d[state]['pixels']==d[state]['view']['digest'] and d[state]['view']['gpu']['different']==0
    n=p['size']
    with zipfile.ZipFile(proof/(key+'.odl')) as z:
        manifest=json.loads(z.read('manifest.json'))
        data=z.read('document.json')
        doc=json.loads(data)
        assert sha(data)==manifest['documentSha256'] and manifest['documentId']==doc['id']==r['Document']
        assert doc['livery']['model']['sha256']==p['sha']
        objects={o['id']:o for o in doc['objects']}
        source=objects[r['Source']]
        assert source['kind']=='shape' and source['state']['type']=='Rectangle' and not source['state']['isLocked']
        def rgba(asset):
            res=next(a for a in doc['resources'] if a['id']==asset)
            b=z.read(res['path'])
            assert sha(b)==Path(res['path']).stem
            return np.frombuffer(b,dtype=np.uint8).reshape(n,n,4)
        guard=rgba(doc['livery']['protectedHash'])[:,:,3]!=0
        assert sha(guard.tobytes())==entry['mask']==r['Mask']
        pixels=rgba(objects[r['Cache']]['state']['rasterAssetId'])
        assert not pixels[guard,3].any()
        assert sha(pixels.tobytes())==r['Calculation']['sha']==d['checks']['cpu']['sha']==d['checks']['gpu']['sha']
    original=(pack/p['texture']).read_bytes()
    exported=(proof/(key+'.dds')).read_bytes()
    assert len(original)==len(exported) and original[:128]==exported[:128] and sha(exported)==d['export']['sha']
    def decode(b):return np.array(Image.open(io.BytesIO(b)).convert('RGBA'))
    old,new=map(decode,[original,exported])
    assert np.array_equal(old[:,:,3],new[:,:,3])
    different=np.any(old!=new,axis=2)
    assert not different[guard].any() and int(different.sum())==d['export']['changed']>0
    mips=max(1,struct.unpack_from('<I',original,28)[0])
    if p['export']=='BC3':
        offset=128
        for level in range(mips):
            size=(n>>level)**2
            def alpha(b):return np.frombuffer(b,np.uint8,size,offset).reshape(-1,16)[:,:8]
            assert np.array_equal(alpha(original),alpha(exported))
            offset+=size
        assert offset==len(original) and mips==7
    else:assert original[131::4]==exported[131::4]
    # Exercices supplémentaires du mode de fonctionnement interactif, sans seconde voie de calcul interne.
    buf=io.BytesIO()
    Image.new('RGBA',(95,44),(213,89,130,255)).save(buf,'PNG')
    req=dict(op='project',key=key,point=r['Hit']['Point'],direction=r['Hit']['Direction'],distance=r['Distance'],
        angle=-8,width=r['Width']*.52,perspective=True,source=base64.b64encode(buf.getvalue()).decode())
    proc=subprocess.run([engine/'python/python.exe','-I','-B',engine/'worker.py','pipe'],
        input=''.join(json.dumps(dict(req,useGpu=g,perspective=pv))+'\n' for g,pv in [(False,False),(True,False),(True,True)]),
        text=True,cwd=engine,capture_output=True,check=True,timeout=100)
    cpu,gpu,perspective=map(json.loads,proc.stdout.splitlines())
    assert cpu['used']=='cpu' and gpu['used']=='gpu' and cpu['cpu']['sha']==gpu['gpu']['sha']
    assert cpu['cpu']['pixels']>0 and gpu['gpu']['kernelMs']>0
    assert perspective['used']=='cpu' and perspective['cpu']['projector']['perspective']
    report['vehicules'][key]=dict(schema=manifest['schemaVersion'],source=source['state']['type'],couple=p,
        proteges=int(guard.sum()),modifies=int(different.sum()),proteges_modifies=0,niveaux_alpha=mips,
        reference=d['reference'],dds=sha(exported),odl=digest(proof/(key+'.odl')),recette=digest(proof/(key+'-projection.json')),
        acquisition=imp,attributs=surfaces,perspective=perspective['cpu'],orthographique=dict(cpu=cpu['cpu'],gpu=gpu['gpu']))
    shots.extend([key+'-'+s for s in ['initial','selection','edition','projection','reouvert']])
for name in shots:
    path=proof/(name+'.png')
    with Image.open(path) as im:
        assert im.width>=1280 and im.height>=720 and im.convert('L').getextrema()[1]>150
        report['captures'][name]=dict(taille=im.size,sha=digest(path))
report['sources']={f.name:digest(f) for f in Path(__file__).resolve().parent.iterdir() if f.suffix in ('.cs','.js','.html','.py','.targets','.cmd','.ps1')}
for f in ['OpenDarkLivery.Candidate.csproj','MainWindow.WorkshopHome.cs','MainWindow.LiveryPreview.cs','MainWindow.ArtworkViews.cs']:
    report['sources'][f]=digest(repo/'Preparation/ODG-Reprise'/f)
assert digest(engine/'worker.py')==report['sources']['worker.py'] and digest(pack/'index.html')==report['sources']['index.html']
assert (pack/'view.js').read_text('utf8').endswith((Path(__file__).parent/'bridge.js').read_text('utf8'))
report['tests']['trx_complements']=digest(work/'tests/controle-20261216-194724-complements.trx')
report['tests']['trx']=digest(work/'tests/integration-007A.trx')
report['mesures']=digest(proof/'mesures.json')
print(json.dumps(report,indent=2))
