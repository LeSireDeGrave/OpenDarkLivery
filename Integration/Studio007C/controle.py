from pathlib import Path
import hashlib,json,sys,zipfile
import xml.etree.ElementTree as ET
w=Path(sys.argv[1])
load=lambda p: json.loads((w/p).read_text('utf8'))
digest=lambda p:hashlib.sha256((w/p).read_bytes()).hexdigest()
compte={}
for run in ['definitif', 'controle-20261216-205503-complements']:
    path=w/'tests'/(run+'.trx')
    c=ET.parse(path).find('.//{*}Counters').attrib
    assert int(c['passed'])==int(c['total']) and int(c['failed'])==0
    compte[run]=int(c['passed'])
assert sum(compte.values())==577
scene=load('banc2/mesures.json')
assert scene['onglet']['sameWindow'] and scene['peugeot2D']
dims=load('DPI/mesures.json')
assert len(dims)==9 and all(d['RenderScaling']==int(k.split('-')[-1])/96 and min(d['view'],d['uv'])>0 for k,d in dims.items())
for k,base,file,moved,cache,skin in [('zhonghua','Z27','BODY_D.dds','Vermillon','Cache27','Z27_BLANC'),('formula','Formula','SkinBase.dds','Final84','Cache84','FA84')]:
    proof=scene[k]
    assert proof['undo'] and proof['redo'] and proof['rebuild'] and proof['undoSource']
    assert all(g['PointerStats']['trusted'] for g in proof['gestures'])
    assert proof['checks']['different']==0 and proof['export']['protectedChanged']==0
    assert load(moved+'/mesures.json')['souris']['PointerStats']['trusted']
    assert (w/moved/'progression.txt').read_text('utf8').strip().endswith('Fin OK')
    assert digest(base+'/'+file)==digest(moved+'/'+file)==digest(cache+'/'+file)
    first=load(base+'/mesures.json')
    assert all(first['placement'+i]['delta']==0 for i in ['1','-1'])
    new=load(cache+'/mesures.json')
    assert new['masks']['independent'] and new['masks']['cascade']
    assert first['final']['Hash']==new['final']['Hash']==load(moved+'/mesures.json')['final']['Hash']
    assert [r['Id'] for r in new['final']['links']]==[r['Id'] for r in first['final']['links']]
    game=list((w/base).glob('ODL_007C_'+skin+'-*.json'))
    assert len(game)>=2
    for p in game:
        result=load(p)
        assert result['sessionRestored'] and result['exit']==0 and result['capture']==digest(p.with_suffix('.jpg')) and result['dds']==digest(base+'/'+file)
    compte[k]=dict(dds=digest(base+'/'+file),csp=len(game),reconstructed=True,links=len(new['final']['links']),mask=new['masks'])
(w/'controle.json').write_text(json.dumps(compte,indent=2))
print(compte)
