"""Adaptateur local sans serveur. Le calcul reste celui des lots 003A, 003B et 006A."""
import sys,json,time,base64,hashlib,copy,io
from pathlib import Path
import numpy as np
from PIL import Image,ImageDraw
app=Path(__file__).resolve().parent
sys.path.insert(0,str(app))
import service as lab
from projectors import Device,projector
from native_dds import export
from studio import Studio
from document import Document,layer

def sha(raw):return hashlib.sha256(raw).hexdigest()
def png(arr):
    b=io.BytesIO()
    Image.fromarray(arr).save(b,'PNG',compress_level=2)
    return b.getvalue()
def prepare():
    report={}
    for key,p in lab.profiles.items():
        lab.activate(key)
        n=p['size']
        mask=lab.engine.mask[::-1].astype(bool)
        base=lab.base[::-1].copy()
        guard=base.copy()
        guard[~mask]=0
        # Le guide ne contient que les triangles du profil réellement chargé.
        guide=Image.new('RGBA',(n,n))
        draw=ImageDraw.Draw(guide)
        triangles=lab.data[0].s.uv.copy()
        triangles[:,:,1]=1-triangles[:,:,1]
        for tri in np.rint(triangles*n).astype(int):
            a,b,c=map(tuple,tri.tolist())
            draw.line((a,b,c,a),fill=(6,185,158,150))
        files={'guide':png(np.asarray(guide)),'base':png(base),'guard':png(guard)}
        for name,value in files.items():(app/f'{key}-{name}.png').write_bytes(value)
        report[key]=dict(profile=p,triangles=len(triangles),protected=int(mask.sum()),mask=sha(mask.tobytes()),
            pixels=sha(base.tobytes()),files={k:sha(v) for k,v in files.items()})
    assert set(report)=={'zhonghua','formula'}
    (app/'catalogue.json').write_text(json.dumps(report,indent=2),'utf8')

def render(q,gpu):
    state=copy.deepcopy(lab.blank)
    state['base']=[0]*4
    doc=Document(state)
    raw=base64.b64decode(q['source'],validate=True)
    asset=doc.asset('png',raw)
    with Image.open(io.BytesIO(raw)) as im:w,h=im.size
    p=projector(center=q['point'],direction=q['direction'],distance=q['distance'],perspective=q['perspective'])
    item=layer(asset,p,0)
    width=q['width']
    item['pose']=[0,0,width,width*h/w,q['angle']]
    state['layers'].append(item)
    model=Studio(doc,lab.data,gpu=False)
    try:
        if gpu:model.device=Device()
        start=time.perf_counter()
        rgba=model.render()[::-1].copy()
        ms=1000*(time.perf_counter()-start)
        assert not rgba[lab.engine.mask[::-1].astype(bool),3].any()
        count=int(np.count_nonzero(rgba[:,:,3]))
        if not count:raise ValueError('Aucun texel visible sur cette surface')
        return rgba,dict(projector=p,pose=item['pose'],pixels=count,sha=sha(rgba.tobytes()),ms=ms,
            device=model.device.name if model.device else 'CPU / OpenMP',kernelMs=model.gpu_ms)
    finally:model.close()

def compute(q):
    key=q['key']
    lab.activate(key)
    if q['op']=='export':
        data=base64.b64decode(q['source'],validate=True)
        im=np.asarray(Image.open(io.BytesIO(data)).convert('RGBA'))
        original=lab.base[::-1]
        mask=lab.engine.mask[::-1].astype(bool)
        assert im.shape==original.shape and np.array_equal(im[mask],original[mask])
        raw=export(lab.profile,lab.PACK,im,original)
        before=(lab.PACK/lab.profile['texture']).read_bytes()
        def read(b):return np.asarray(Image.open(io.BytesIO(b)).convert('RGBA'))
        old,new=read(before),read(raw)
        assert raw[:128]==before[:128] and np.array_equal(old[:,:,3],new[:,:,3])
        assert np.array_equal(old[mask],new[mask])
        if lab.profile['export']=='BC3':
            assert np.array_equal(np.frombuffer(before[128:],np.uint8).reshape(-1,16)[:,:8],np.frombuffer(raw[128:],np.uint8).reshape(-1,16)[:,:8])
        return dict(data=base64.b64encode(raw).decode(),sha=sha(raw),protected=int(mask.sum()),changed=int((old!=new).any(2).sum()),protectedChanged=0,alpha=True)
    if q['op']=='reference':
        expected=json.loads((app/'temoins.json').read_text('utf8'))[key]
        lab.reset(json.loads((app/(key+'.odl3b')).read_text('utf8')))
        image=lab.engine.render()[::-1]
        raw=export(lab.profile,lab.PACK,image,lab.base[::-1])
        assert sha(raw)==expected['dds'] and raw==(app/(key+'.dds')).read_bytes()
        assert sha(image.tobytes())==expected['composite']
        return dict(sha=sha(raw),pixels=sha(image.tobytes()))
    response={}
    # La spécialisation perspective de 003B exécute perspective.dll sur CPU.
    if q.get('useGpu') and not q['perspective'] and not q.get('compare'):
        try:
            pixels,stats=render(q,True)
            return dict(gpu=stats,used='gpu',data=base64.b64encode(png(pixels)).decode())
        except (RuntimeError,OSError) as exc:response['gpuError']=str(exc)
    pixels,stats=render(q,False)
    response.update(cpu=stats,used='cpu')
    if q.get('compare') and not q['perspective']:
        try:
            gpu,info=render(q,True)
            response.update(gpu=info,different=int((gpu!=pixels).any(2).sum()))
            if q.get('useGpu') and not response['different']:
                response['used']='gpu'
                pixels=gpu
        except (RuntimeError,OSError) as exc:response['gpuError']=str(exc)
    response['data']=base64.b64encode(png(pixels)).decode()
    return response

if sys.argv[1]=='prepare':prepare()
else:
    for line in sys.stdin:
        try:result=compute(json.loads(line))
        except Exception as exc:result={'error':str(exc) or type(exc).__name__}
        print(json.dumps(result,separators=(',',':')),flush=True)
