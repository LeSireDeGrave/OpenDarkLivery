from pathlib import Path
import sys,os,io,base64,json,time,copy,struct,hashlib
from http.server import ThreadingHTTPServer as HTTPServer,SimpleHTTPRequestHandler
from threading import Lock
command_lock=Lock()
from types import SimpleNamespace
import numpy as np
from PIL import Image
A=Path(__file__).parent;W=A/'web'
sys.path[:0]=[str(A/'lot003b'),str(A/'lot003a'),str(A/'lot002'),str(A)]
from document import Document,layer
from studio import Studio,encoded
from scene import load_gt
from projectors import projector,frame
from epreuve import occupancy
class Body(SimpleNamespace):
    def rebuild(self):pass
PACK=A.parents[2]/'Parc-local'
profiles=json.loads((A/'profiles.json').read_text('utf8'))
profiles={key:p for key,p in profiles.items() if all((PACK/p[field]).is_file() for field in ('mesh','texture'))}
sessions={}
active=None
def activate(key):
    global active,profile,doc,engine,data,blank,base,size
    if key==active:return
    p=profiles[key]
    if active:sessions[active]=(doc,engine,data,blank,base)
    if key in sessions:
        doc,engine,data,blank,base=sessions.pop(key)
    else:
        path=PACK/p['mesh'];raw=path.read_bytes()
        gl=json.loads(raw[20:20+struct.unpack_from('<I',raw,12)[0]])
        idx=next(i for i,m in enumerate(gl['materials']) if m['name']==p['material'])
        s,others,sha=load_gt(path,idx,p['channel'],p['nodes'])
        if sha!=p['sha'] or hashlib.sha256((PACK/p['texture']).read_bytes()).hexdigest()!=p['atlas']:raise ValueError('Couple maillage–atlas incompatible')
        if not len(s.xyz):raise ValueError('Aucune surface du profil')
        s.uv[:,:,1]-=p['tile']
        n=np.cross(s.xyz[:,1]-s.xyz[:,0],s.xyz[:,2]-s.xyz[:,0])
        if p['mask']!='unique-coverage':raise ValueError('Protection inconnue')
        mask=occupancy(s.uv,p['size'])!=1
        if p.get('mask_png'):mask|=np.asarray(Image.open(PACK/p['mask_png']).convert('L'))[::-1]>0
        a=Body(s=s,parts=np.zeros(len(n),int),normal=n/np.maximum(np.linalg.norm(n,axis=1)[:,None],1e-15),records=[],blocked=set())
        data=(a,others,0,sha)
        blank=dict(version=1,model=p['mesh'],sha256=sha,atlas=encoded(s.uv.astype('<f4')),size=[p['size']]*2,base=[255]*4,protected=encoded(np.packbits(mask)),decisions=[],assets={},layers=[],groups=[])
        base=np.asarray(Image.open(PACK/p['texture']).convert('RGB').convert('RGBA'))[::-1].copy()
        reset(copy.deepcopy(blank))
    profile=p;size=p['size'];active=key


def reset(state):
    global doc,engine
    if state.get('version')!=1 or state.get('model')!=blank['model']:raise ValueError('Document incompatible')
    for k in ('sha256','size','protected','atlas','decisions'):
        if state[k]!=blank[k]:raise ValueError('Profil ou protection incompatible')
    for key,a in state['assets'].items():
        if hashlib.sha256(base64.b64decode(a['bytes'],validate=True)).hexdigest()!=key:raise ValueError('Ressource altérée')
    d=Document(state);e=Studio(d,data,gpu=False);e.native_base=base
    e.render();doc,engine=d,e
if profiles:activate(next(iter(profiles)))
def command(q):
    clock=time.perf_counter();projector_ms=0;op=q['op'];id=q.get('id');selected=id
    if op=='profile':
        activate(q['profile']);op='read'
    if op=='save':return doc.state
    if op=='hit':
        u,v=q['uv'];idx=min((size-1),int(u*size))+((size-1)-min((size-1),int(v*size)))*size
        for l in reversed(doc.state['layers']):
            cached=engine.layers.get(l['id'])
            if cached and np.any((cached[1]==idx)&(cached[2][:,3]>0)):return {'id':l['id']}
        return {'id':None}
    if op=='v6':
        import zipfile
        with zipfile.ZipFile(io.BytesIO(base64.b64decode(q['data']))) as z:
            manifest=json.loads(z.read('manifest.json'));raw=z.read('document.json');d=json.loads(raw)
            if hashlib.sha256(raw).hexdigest().lower()!=manifest['documentSha256'].lower():raise ValueError('Empreinte du document ODL incorrecte')
            return dict(titre=d.get('title'),manifest=manifest,calques=len(d['layers']),objets=len(d['objects']))
    if op=='open':reset(q['state']);selected=None
    elif op=='new':reset(copy.deepcopy(blank));selected=None
    elif op in ('undo','redo'):doc.history(op=='redo')
    elif op=='export':
        from native_dds import export
        raw=export(profile,PACK,engine.render()[::-1],base[::-1])
        return {'bytes':base64.b64encode(raw).decode()}
    elif op=='gt':
        gt=Studio(Document.load(PACK/'Aurel-28.odl3b'),gpu=False)
        try:
            b=io.BytesIO();Image.fromarray(gt.render()[::-1]).save(b,'PNG');return {'bytes':base64.b64encode(b.getvalue()).decode()}
        finally:gt.close()
    elif op!='read':
        engine.changed=np.array([],dtype=int);engine.visibility_ms=0
        distance=float(q.get('distance',8));perspective=bool(q.get('perspective',False))
        if op in ('place','move','projector') and (not np.isfinite(distance) or distance<=0):raise ValueError('Recul positif requis')
        with doc.edit():
            if op=='place':
                asset=doc.asset('png',base64.b64decode(q['png']));prepare=time.perf_counter();p=projector(center=q['point'],direction=q['direction'],distance=distance,perspective=perspective);projector_ms=(time.perf_counter()-prepare)*1000
                l=layer(asset,p,0);l.update(name=q['name'],pose=[0,0,q['width'],q['width']/q['aspect'],0],original=doc.asset(q['ext'],base64.b64decode(q['original'])))
                if q.get('art'):l['art']=q['art']
                doc.state['layers'].append(l);selected=l['id']
            elif op=='art':
                current=doc.effective(id)
                previous=current.get('art')
                if not previous or previous.get('kind')!=q['art'].get('kind'):raise ValueError('Source structurée incompatible')
                original=doc.asset('svg',base64.b64decode(q['original'],validate=True))
                key=doc.asset('png',base64.b64decode(q['png'],validate=True))
                changes=dict(source=key,original=original,art=q['art'])
                if previous['kind']=='text' and current['name']==previous['text']+'.svg':
                    changes['name']=q['art']['text']+'.svg'
                doc.change(id,**changes)
            elif op=='tint':
                key=doc.asset('png',base64.b64decode(q['png'],validate=True))
                doc.change(id,source=key,original=key)
            elif op=='change':doc.change(id,**q['fields'])
            elif op=='move':
                l=doc.effective(id);prepare=time.perf_counter();p=projector(center=q['point'],direction=q['direction'],distance=distance,perspective=perspective)
                doc.change(id,projector=p,pose=[0,0,*l['pose'][2:]])
            elif op=='projector':
                prior=doc.effective(id)['projector'];axis=np.array(prior['direction']);center=np.array(prior['origin'])-axis*prior['focale']
                p=projector(center=center,direction=q.get('direction') or axis,distance=distance,perspective=perspective)
                doc.change(id,projector=p)
            elif op=='duplicate':selected=doc.duplicate(id,q.get('linked',False))
            elif op=='delete':doc.delete(id);selected=None
            elif op=='order':doc.order(id,q['offset'])
            elif op=='unlink':doc.unlink(id)
            elif op=='group':
                name=q['name'].strip()
                if name and name not in doc.state['groups']:doc.state['groups'].append(name)
                doc.change(id,group=name)
            elif op=='mask':
                im=Image.open(io.BytesIO(base64.b64decode(q['png']))).convert('L').resize((size,size))
                doc.change(id,mask=encoded(np.packbits(np.asarray(im)[::-1]>127)))
            elif op=='groupvisible':
                group=doc.get(id).get('group')
                if not group:raise ValueError('Affecter un groupe')
                show=not doc.get(id)['visible']
                for l in doc.state['layers']:
                    if l.get('group')==group:doc.change(l['id'],visible=show)
            else:raise ValueError(op)
            if op in ('move','place','projector'):
                start=time.perf_counter()
                engine.render()
    im=engine.render();composed=time.perf_counter()
    tiles=[];n=size;edge=64
    full=op in ('new','open','read')
    if full:boxes=[(0,0,n,n)]
    else:
        y,x=np.divmod(engine.changed,n);stride=(n+edge-1)//edge
        ids=np.unique(((n-1-y)//edge)*stride+x//edge)
        boxes=[]
        for row in np.unique(ids//stride):
            cols=ids[ids//stride==row]%stride
            for run in np.split(cols,np.where(np.diff(cols)>1)[0]+1):
                boxes.append((int(run[0])*edge,int(row)*edge,min(n,int(run[-1]+1)*edge),min(n,int(row+1)*edge)))
    for x,y,r,b in boxes:
        patch=np.ascontiguousarray(im[::-1][y:b,x:r])
        if full:
            buf=io.BytesIO();Image.fromarray(patch).save(buf,'PNG',compress_level=1);raw=buf.getvalue()
        else:raw=patch.tobytes()
        tiles.append([x,y,r-x,b-y,base64.b64encode(raw).decode()])
    vis=engine.visibility_ms
    return dict(tiles=tiles,full=full,size=n,ms=(composed-clock)*1000,projector_ms=projector_ms,visibility_ms=vis,encode_ms=(time.perf_counter()-composed)*1000,
 selected=selected,layers=[{k:l.get(k) for k in ('id','name','pose','visible','locked','group','master','opacity','projector','source','original','art')} for l in [dict(doc.effective(x['id']),master=x.get('master')) for x in doc.state['layers']]],undo=len(doc.past),redo=len(doc.future))
class Handler(SimpleHTTPRequestHandler):
    def __init__(self,*args,**kw):super().__init__(*args,directory=str(W),**kw)
    def translate_path(self,path):
        local=Path(super().translate_path(path))
        if local.parent==W and (PACK/local.name).is_file():return str(PACK/local.name)
        if local==W and not profiles:return str(W/'installation.html')
        return str(local)
    def do_GET(self):
        if self.path=='/profiles.json':
            raw=json.dumps(profiles).encode();self.send_response(200);self.send_header('Content-Type','application/json');self.send_header('Content-Length',str(len(raw)));self.end_headers();self.wfile.write(raw)
        else:super().do_GET()
    def log_message(self,*args):pass
    def do_POST(self):
        if self.path!='/edit' or self.headers.get('Origin')!=f'http://127.0.0.1:{self.server.server_port}':self.send_error(403);return
        try:
            request=json.loads(self.rfile.read(int(self.headers['Content-Length'])))
            with command_lock:result=command(request)
            code=200
        except Exception as exc:result={'error':str(exc)};code=400
        raw=json.dumps(result).encode();self.send_response(code);self.send_header('Content-Type','application/json');self.send_header('Content-Length',str(len(raw)));self.end_headers();self.wfile.write(raw)
if __name__=='__main__':
    server=HTTPServer(('127.0.0.1',0),Handler);print(server.server_port,flush=True);server.serve_forever()


