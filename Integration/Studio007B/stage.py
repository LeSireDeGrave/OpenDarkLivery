"""ODL 007B. Construire un parc privé et un moteur local sans fenêtre Electron."""
from pathlib import Path
import hashlib, json, shutil, sys, os
here=Path(__file__).resolve().parent
lab=Path(sys.argv[1]).resolve()
out=Path(sys.argv[2]).resolve()
source=lab/'candidate-006b2/Application/resources/app'
engine=out/'Engine/resources/app'
pack=out/'Parc-local'
web=source/'web'
def sha(p):
    with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def copy(a,b):
    b.parent.mkdir(parents=True,exist_ok=True)
    if not b.exists() or a.stat().st_size!=b.stat().st_size or a.stat().st_mtime_ns!=b.stat().st_mtime_ns:shutil.copy2(a,b)
def tree(a,b):
    for f in a.rglob('*'):
        if f.is_file() and '__pycache__' not in f.parts:copy(f,b/f.relative_to(a))
assert json.loads((source/'package.json').read_text('utf8'))['version']=='0.6.3'
copy(here/'RESSOURCES.md',out/'Notices/Studio007B.md')
for sub in ['python','licences','lot002','lot003a','lot003b']:tree(source/sub,engine/sub)
for f in ['epreuve.py','service.py','profiles.json','native_dds.py','acquisition.py']:copy(source/f,engine/f)
copy(here/'worker.py',engine/'worker.py')
# Conserver le lecteur MIT et les deux profils d'acquisition hors de la vue Web.
tools=engine/'outils'
for f in ['LICENSE','src/acgltf/__init__.py','src/acgltf/convert.py','src/acgltf/kn5.py']:
    copy(lab/'mesh-solution-001/outils'/f,tools/f)
for f in ['formula-k.json','zhonghua.json']:copy(lab/'mesh-solution-002/profils'/f,tools/'profils'/f)
adapter=(lab/'mesh-solution-002/importer_kn5.py').read_text('utf8')
old_path="ROOT.parent/'mesh-solution-001/outils/src'"
assert adapter.count(old_path)==1
(tools/'importer_kn5.py').write_text(adapter.replace(old_path,"ROOT/'src'"),'utf8')
# Le module livré en 006B2 utilise le noyau du lot 003A, absent du paquet Electron.
assert sha(lab/'lot003a/opencl.py')==sha(engine/'lot003a/opencl.py')
for f in ['cpu.c','projection.cl']:copy(lab/'lot003a'/f,engine/'lot003a'/f)
for f in ['profiles.json']:copy(source/f,pack/f)
for f in ['materiaux.js','studio.exr','courtyard.exr','license.txt']:copy(web/f,pack/f)
for f in ['LICENSE','build/three.module.js','build/three.core.js']:copy(web/'three'/f,pack/'three'/f)
# Inclure les modules déclarés dans le graphe des chargeurs et des contrôles.
import re
def module(f):
    if f in done:return
    done.add(f)
    src=web/'three'/f
    copy(src,pack/'three'/f)
    for name in re.findall(r"""(?:from\s*|import\s*)['"](\.[^'"]+\.js)['"]""",src.read_text('utf8')):
        module((src.parent/name).resolve().relative_to((web/'three').resolve()))
done=set()
for name in ['loaders/EXRLoader.js','loaders/GLTFLoader.js','controls/OrbitControls.js']:
    module(Path('examples/jsm')/name)
app=(web/'app.js').read_text('utf8')
# Réutiliser le rendu, le banc, le picking et les transferts GPU. Le shell et l'éditeur restent dans ODL.
def cut(start,end):
    global app
    i=app.index(start);j=app.index(end,i);app=app[:i]+app[j:]
cut("el('project').onclick=", "el('light').onchange=")
cut('function calibration()', 'function uvAttribute()')
cut("el('project').onclick=", 'var documentCanvas')
cut('workshop.thumb=', 'workshop.backdrop=')
app=app.split('workshop.corners=')[0]
app=app.replace("await loadVehicle(Object.keys(profileMap)[0])","await loadVehicle(settings.get('car'))")
app=app.replace("renderer.setPixelRatio(1)","renderer.setPixelRatio(Math.min(2,devicePixelRatio))")
app=app.replace("if(vehicle!=='zhonghua'&&vehicle!=='gt')return;", "if(profileMap[vehicle])return;")
app=app.replace("hits.push({pos,normal,face:i/3})","hits.push({pos,normal,face:i/3,node:obj.name})")
app=app.replace("{pos,normal,face}=hits[0]","{pos,normal,face,node}=hits[0]").replace("uv:[u,v],face};","uv:[u,v],face,node};")
app=app.replace("face:hit.faceIndex};","face:hit.faceIndex,node:hit.object.name};")
(pack/'view.js').write_text(app+'\n'+(here/'bridge.js').read_text('utf8'),'utf8')
copy(here/'index.html',pack/'index.html')
for key,p in json.loads((source/'profiles.json').read_text('utf8')).items():
    for field in ('texture','mesh'):
        path=source.parents[2]/'Parc-local'/p[field]
        assert sha(path)==p['sha' if field=='mesh' else 'atlas']
        copy(path,pack/path.name)
    copy(lab/'candidate-006b2/preuves'/('Sources-'+key+'.odl3b'),engine/(key+'.odl3b'))
    copy(lab/'candidate-006b2/preuves'/('Sources-'+key+'.dds'),engine/(key+'.dds'))
copy(lab/'candidate-006b2/preuves/sources.json',engine/'temoins.json')
os.environ['PYTHONDONTWRITEBYTECODE']='1'
import subprocess
subprocess.run([engine/'python/python.exe','-I','-B',engine/'worker.py','prepare'],check=True)
