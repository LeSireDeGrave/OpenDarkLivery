import zipfile,json,sys,shutil
from pathlib import Path
w=Path(sys.argv[1])
for folder,key,out in [('Z27','zhonghua','Vermillon'),('Formula','formula','Corail')]:
    p=w/folder/(key+'.odl')
    if not p.exists():continue
    dest=w/'transfert'
    dest.mkdir(exist_ok=True)
    target=dest/(out+'.odl')
    if not target.exists():shutil.copyfile(p,target)
    assert target.read_bytes()==p.read_bytes()
    with zipfile.ZipFile(p) as src:
        d=json.loads(src.read('document.json'))
        asset=d['studio007B'][0]['cacheHash']
        skip=next(r['path'] for r in d['resources'] if r['id']==asset)
        print(out,skip)
        repair=dest/(out+'-sans-cache.odl')
        if not repair.exists():
            with zipfile.ZipFile(repair,'x',zipfile.ZIP_DEFLATED) as z:
                for name in src.namelist():
                    if name!=skip:z.writestr(name,src.read(name))
