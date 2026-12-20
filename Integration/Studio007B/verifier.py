"""Vérification en lecture seule de la livraison B."""
from pathlib import Path
import numpy as np
from PIL import Image
import sys,json,hashlib,zipfile,xml.etree.ElementTree as ET
lab,work=map(Path,sys.argv[1:3])
proof=work/'preuves'
out=work/'art/bin/OpenDarkLivery.Candidate/Integration007B/net10.0'
def sha(data):return hashlib.sha256(data).hexdigest()
def read(path):return json.loads(path.read_bytes())
def check(p):
    with zipfile.ZipFile(p) as z:
        m=json.loads(z.read('manifest.json'))
        assert m['format']=='OpenDarkLivery.007B-preview'
        raw=z.read('document.json')
        assert sha(raw)==m['documentSha256']
        d=json.loads(raw)
        link,=d['studio007B']
        objects={o['id']:o for o in d['objects']}
        assert objects[link['source']]['state']['type']=='Rectangle'
        assert d['livery']['protectedLayer']==link['guard']
        assert d['id']==m['documentId']==link['document']
        assert objects[link['cache']]['state']['rasterAssetId']==link['cacheHash']
        assert all(k in link for k in ['sourceHash','width','height','angle','id','hit','mesh','atlas','mask','material','channel'])
        return link
assert __debug__
measures=read(proof/'mesures.json')
assert measures['peugeot2D'] and 'erreur' not in measures
result={}
for key in ('zhonghua','formula'):
    p=proof/(key+'.odl')
    link=check(p)
    q=measures[key]
    assert len(q['gestures'])==3 and q['undoSource'] and q['undo'] and q['redo'] and q['rebuild']
    assert q['export']['protectedChanged']==0 and q['checks']['different']==0
    assert sha((proof/(key+'.dds')).read_bytes())==q['export']['sha']
    fresh=work/('vierge-'+key)
    file,=fresh.rglob('Atelier renommé.odl')
    assert file.read_bytes()==p.read_bytes() and not (fresh/'Profil/Projections').exists()
    data=read(fresh/'mesures.json')['portable']
    assert data['original']==q['projection']['pixels'] and data['after']!=data['original']
    assert all(data[k]==link[k.lower()] for k in ('Source','Cache','Id'))
    with zipfile.ZipFile(p) as z:
        doc=json.loads(z.read('document.json'))
        asset=next(a for a in doc['resources'] if a['id']==link['cacheHash'])
        coverage=np.frombuffer(z.read(asset['path']),np.uint8).reshape(asset['height'],asset['width'],4)[:,:,3]!=0
    base=np.array(Image.open(out/'Parc-local'/('base.dds' if key=='zhonghua' else 'SkinBase.dds')).convert('RGBA'))
    def extra_pixels(folder):
        current=np.array(Image.open(folder/(key+'.dds')).convert('RGBA'))
        return int(np.sum((base!=current).any(2)&~coverage))
    extra=extra_pixels(proof)
    assert extra==0
    result[key]=dict(horsProjection007B=extra,horsProjection007A=extra_pixels(work.parent/'Integration007A'/'preuves'),archive=sha(p.read_bytes()),relation=link,profilVierge=data,gestes=q['gestures'])
def suite(p):
    return {r.get('testName'):r.get('outcome') for r in ET.parse(p).findall('.//{*}UnitTestResult')}
clone=read(work/'vierge-zhonghua/mesures.json')['clone']
with zipfile.ZipFile(work/'vierge-zhonghua/Groupe-texte-clone.odl') as z:
    doc=json.loads(z.read('document.json'))
    assert len(doc['studio007B'])==2
    assert any(v['id']==clone['projection'] and v['source']==clone['Id'] for v in doc['studio007B'])
    assert {clone['Id'],clone['SourceId'],clone['textId']}<={o['id'] for o in doc['objects']}
result['clone']=clone
tested=suite(work/'tests/final007B.trx')
assert tested==suite(work.parent/'Integration007A/tests/integration-007A.trx') and len(tested)==568 and set(tested.values())=={'Passed'}
dll='OpenDarkLivery.Candidate.dll'
binary=sha((out/dll).read_bytes())
assert binary==sha((work/'art/bin/qualification/Integration007B/net10.0'/dll).read_bytes())
extra=suite(work/'tests/controle-20261216-202028-complements.trx')
assert len(extra)==9 and set(extra.values())=={'Passed'} and not set(extra).intersection(tested)
assert sha((work/'art/complements'/dll).read_bytes())==binary
assert sha((work.parents[1]/'bin/OpenDarkLivery.Candidate/Release/net10.0'/dll).read_bytes())=='89a75c1299649cd1b3142553d505839467e3ef58f906df52b31f71b5be4ad9d9'
print(json.dumps(dict(complements=len(extra),tests=len(tested),dll=binary,preuves=result),indent=2))
