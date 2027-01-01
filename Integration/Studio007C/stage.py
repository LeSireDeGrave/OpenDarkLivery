from pathlib import Path
import sys,shutil
here=Path(__file__).parent
out=Path(sys.argv[2])
base=Path(str(out).replace('Integration007C','Integration007B'))
assert base!=out
for folder in ('Engine','Parc-local'):
    if not (out/folder).exists():shutil.copytree(base/folder,out/folder)
pack=out/'Parc-local'
js=(base/'Parc-local/view.js').read_text('utf8').split('// Seule la vue du laboratoire')[0]
assert 'const send=' not in js
js=js.replace("entry.mat.color.multiplyScalar(.6);entry.mat.specularColor.set(0x720c16);","if(liveTexture){entry.mat.color.set(0xffffff);entry.mat.specularColor.set(0xffffff)}else{entry.mat.color.multiplyScalar(.6);entry.mat.specularColor.set(0x720c16)}")
(pack/'view.js').write_text(js+'\n'+(here/'bridge.js').read_text('utf8')+'\n'+(here/'studies.js').read_text('utf8'),'utf8')
for name in ['index.html']:shutil.copy2(here/name,pack/name)
for name in ['worker.py']:shutil.copy2(here/name,out/'Engine/resources/app'/name)
(out/'Notices').mkdir(exist_ok=True)
shutil.copy2(here/'RESSOURCES.md',out/'Notices/Studio007C.md')

for key in ('formula','zhonghua'):
    image=out.parents[4]/'etudes'/(key+('3.png' if key=='zhonghua' else '1.png'))
    if image.exists():shutil.copy2(image,pack/(key+'-thumb.png'))
