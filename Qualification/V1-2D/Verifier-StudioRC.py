from pathlib import Path
import hashlib,json,sys,zipfile
import xml.etree.ElementTree as ET

work,prior=map(Path,sys.argv[1:3])
def sha(path):
    with path.open('rb') as s:return hashlib.file_digest(s,'sha256').hexdigest()
def load(path):return json.loads(path.read_text('utf8'))
def read(path):
    with zipfile.ZipFile(path) as archive:
        return (json.loads(archive.read("manifest.json")),json.loads(archive.read("document.json")))
result={}
for suite in ('non-regression','complements'):
    counters=ET.parse(work/'tests'/f'{suite}.trx').find('.//{*}Counters').attrib
    assert counters['passed']==counters['total'] and counters['failed']=='0'
    result[suite]=int(counters['passed'])
banc=load(work/'banc/mesures.json')
assert banc['peugeot2D'] and banc['onglet']['sameWindow']
for key,label,source,filename in [('zhonghua','Z27','Vermillon','BODY_D.dds'),('formula','Formula','Corail','SkinBase.dds')]:
    local=work/f'portabilite-{key}'
    assert (local/'progression.txt').read_text('utf8').strip().endswith('Fin OK')
    old, d=read(prior/'transfert'/(source+'.odl'))
    new, r=read(local/(key+'.odl'))
    assert old['format']=='OpenDarkLivery.007C-preview'
    assert new['format']=='OpenDarkLivery.Projections.v1'
    assert old['schemaVersion']==new['schemaVersion']
    assert [x['id'] for x in d['studio007B']]==[x['id'] for x in r['studio007B']]
    assert sha(local/filename)==sha(prior/label/filename)
    assert banc[key]['checks']['different']==0
    assert banc[key]['export']['protectedChanged']==0
    result[key]=dict(dds=sha(local/filename),source=new['format'],gestesWindows=sum(g['PointerStats'].get('trusted',False) for g in banc[key]['gestures']))
assert (work/'registre/progression.txt').read_text('utf8').strip().endswith('Fin OK')
assert (work/'registre/formula-recette.odl').is_file()
result['registre']='Profil ajouté après compilation'
(work/'controle.json').write_text(json.dumps(result,indent=2,ensure_ascii=False),encoding='utf8')
print(result)
