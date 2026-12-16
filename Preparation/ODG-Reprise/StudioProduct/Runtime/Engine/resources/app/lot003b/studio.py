import base64,hashlib,json,time
from collections import OrderedDict
from copy import copy
import numpy as np
from projectors import HERE,model,visibility,Device,GLB
from engine import png
from graphics import decode,sample
from document import Document

def encoded(a):
    return base64.b64encode(np.ascontiguousarray(a).tobytes()).decode()

def fresh(a,sha,n):
    mask=np.zeros((n,n),np.uint8)
    mask[n//2:n//2+1]=1
    return Document(dict(version=1,model=GLB.name,sha256=sha,atlas=encoded(a.s.uv.astype('<f4')),size=[n,n],
                         protected=encoded(np.packbits(mask)),base=[36,46,54,255],decisions=[],assets={},layers=[]))

def unpack(bits,shape):
    raw=base64.b64decode(bits,validate=True)
    count=int(np.prod(shape))
    if len(raw)!=(count+7)//8:raise ValueError('Dimensions du masque incompatibles')
    return np.unpackbits(np.frombuffer(raw,np.uint8),count=count).reshape(shape)

class Studio:
    def __init__(self,doc,model_data=None,gpu=True):
        self.doc=doc
        self.a,self.others,self.seed,sha=model_data or model()
        self.a=copy(self.a)
        self.a.records=[row.copy() for row in self.a.records]
        st=doc.state
        if sha!=st['sha256'] or encoded(self.a.s.uv.astype('<f4'))!=st['atlas']:raise ValueError('Couple maillage–atlas incompatible')
        self.original=[r['etat'] for r in self.a.records]
        self.graph_key=None
        self.device=None
        if gpu:
            try:self.device=Device()
            except (RuntimeError,OSError):pass
        self.maps=OrderedDict();self.graphics=OrderedDict()
        self.layers={};self.order=[]
        self.vram=0;self.gpu_ms=0
        self.config=None;self.visibility_ms=0;self.changed=np.array([],dtype=int)

    def close(self):
        if self.device:self.device.close()

    def map(self,l):
        key=json.dumps([l['projector'],l['scope']],sort_keys=True)
        if key not in self.maps:
            started=time.perf_counter();value=visibility(self.a,self.others,l['projector'],l['scope'],self.mask,self.device)
            self.vram=max(self.vram,value[3]);self.gpu_ms+=value[4]
            self.visibility_ms+=(time.perf_counter()-started)*1000;self.maps[key]=value[:3]
            if len(self.maps)>12:self.maps.popitem(last=False)
        self.maps.move_to_end(key)
        return self.maps[key]

    def footprint(self,l):
        idx,xy,_=self.map(l)
        x,y,w,h,ang=l['pose']
        if min(w,h)<=0:raise ValueError('Dimensions positives attendues')
        rad=np.deg2rad(ang);c,s=np.cos(rad),np.sin(rad)
        dx=xy[:,0]-x;dy=xy[:,1]-y
        u=(dx*c+dy*s)/w+.5;v=(-dx*s+dy*c)/h+.5
        use=(u>=0)&(u<=1)&(v>=0)&(v<=1)
        if l['mask']:use &= ~unpack(l['mask'],self.mask.shape).ravel()[idx].astype(bool)
        u=u[use];v=v[use];idx=idx[use]
        key=(l['source'],int(max(self.mask.shape)*l['quality']))
        if key not in self.graphics:
            self.graphics[key]=decode(self.doc.state['assets'][key[0]],key[1])
            if len(self.graphics)>16:self.graphics.popitem(last=False)
        color=sample(self.graphics[key],1-u if l['mirror'][0] else u,1-v if l['mirror'][1] else v)
        color*=np.clip(l['opacity'],0,1)
        keep=color[:,3]>0
        return idx[keep],color[keep]

    def render(self):
        st=self.doc.state
        w,h=st['size']
        configuration=(w,h,st['protected'],tuple(st['base']),json.dumps(st['decisions']))
        if configuration!=self.config:
            for r,state in zip(self.a.records,self.original):r['etat']=state
            self.a.rebuild()
            for index,accept in st['decisions']:self.a.correct(index,accept)
            self.mask=unpack(st['protected'],(h,w))
            self.maps.clear();self.layers={};self.order=[]
            self.image=np.empty((h,w,4),np.uint8);self.image[:]=getattr(self,'native_base',st['base'])
            self.config=configuration
        current={};dirty=[]
        for item in st['layers']:
            l=self.doc.effective(item['id'])
            if not l['visible']:continue
            key=json.dumps(l,sort_keys=True)
            prev=self.layers.get(l['id'])
            if prev is None or prev[0]!=key:
                idx,col=self.footprint(l)
                prev=(key,idx,col);dirty.append(idx)
            current[l['id']]=prev
        order=list(current)
        for id,prev in self.layers.items():
            if id not in current or current[id] is not prev or order.index(id)!=self.order.index(id):dirty.append(prev[1])
        self.layers=current;self.order=order
        self.last_dirty=0
        if dirty:
            changed=np.unique(np.concatenate(dirty))
            self.changed=changed;self.last_dirty=len(changed)
            values=self.native_base.reshape(-1,4)[changed].astype(np.float32)/255 if hasattr(self,'native_base') else np.broadcast_to(np.array(st['base'],np.float32)/255,(len(changed),4)).copy()
            values[:,:3]*=values[:,3,None]
            for _,idx,col in current.values():
                ii=np.searchsorted(changed,idx)
                use=ii<len(changed)
                if len(changed):use &= changed[np.minimum(ii,len(changed)-1)]==idx
                dst=ii[use];src=col[use]
                values[dst]=src+values[dst]*(1-src[:,3,None])
            values[:,:3]/=np.where(values[:,3:,]>0,values[:,3:],1)
            values[values[:,3]==0,:3]=np.asarray(st['base'][:3])/255
            self.image.reshape(-1,4)[changed]=np.clip(np.rint(values*255),0,255).astype(np.uint8)
        return self.image

    def fit(self,l):
        _,xy,_=self.map(l)
        lo=xy.min(0);hi=xy.max(0);size=hi-lo
        if l['aspect']:size=np.array(l['pose'][2:4])*min(size/np.array(l['pose'][2:4]))
        return [*((lo+hi)/2),*size,0.]

    def export(self,path):
        rgba=self.render().view(np.uint32).reshape(self.mask.shape)
        png(path,rgba,True)
        reread=np.empty_like(rgba);png(path,reread,False)
        if not np.array_equal(rgba,reread):raise ValueError('Relecture RGBA différente')

