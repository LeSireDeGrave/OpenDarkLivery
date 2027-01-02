from pathlib import Path
import sys,os,io,base64,json,time,copy,struct,hashlib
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
