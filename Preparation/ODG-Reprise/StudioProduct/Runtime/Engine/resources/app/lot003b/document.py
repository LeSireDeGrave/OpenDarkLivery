"""Document autonome. UV et décisions appartiennent au couple modèle–atlas."""
from copy import deepcopy
from pathlib import Path
import base64, hashlib, json, os, uuid
from contextlib import contextmanager

def uid(): return uuid.uuid4().hex

def layer(source,projector,seed):
    return dict(id=uid(),source=source,projector=projector,scope=[int(seed)],pose=[0,0,1,1,0],
                mirror=[False,False],aspect=True,opacity=1.,visible=True,locked=False,mask=None,quality=1)

def sized_pose(previous,requested,lock):
    pose=list(requested)
    if lock and pose[2:4]!=previous[2:4]:
        axis=2 if pose[2]!=previous[2] else 3
        pose[5-axis]=previous[5-axis]*pose[axis]/previous[axis]
    if min(pose[2:4])<=0:raise ValueError('Dimensions positives attendues')
    return pose

class Document:
    def __init__(self,state):
        self.state=state
        self.past=[]
        self.future=[]

    @contextmanager
    def edit(self):
        old=deepcopy(self.state)
        try: yield self
        except BaseException:
            self.state=old
            raise
        if self.state!=old:
            self.past.append(old)
            self.future.clear()

    def asset(self,ext,raw):
        key=hashlib.sha256(raw).hexdigest()
        self.state['assets'][key]=dict(ext=ext.lower().lstrip('.'),bytes=base64.b64encode(raw).decode())
        return key

    def get(self,id):
        return next(v for v in self.state['layers'] if v['id']==id)

    def effective(self,id):
        item=deepcopy(self.get(id))
        if 'master' in item:
            base=deepcopy(self.get(item['master']))
            p=deepcopy(base['projector'])
            for key in ('direction','origin','up'): p[key][0]*=-1
            base['projector']=p
            base['pose'][0]*=-1
            base['pose'][4]*=-1
            # A right-handed frame on the opposite side keeps glyphs readable.
            for k in ('id','visible','locked'):base[k]=item[k]
            base.update(item.get('local',{}))
            if 'pose_offset' in item:
                dx,dy,sx,sy,da=item['pose_offset']
                x,y,w,h,ang=base['pose']
                base['pose']=[x+dx,y+dy,w*sx,h*sy,ang+da]
            return base
        return item

    def change(self,id,**changes):
        item=self.get(id)
        if item['locked'] and set(changes)!={'locked'}: raise ValueError('Calque verrouillé')
        for k,v in changes.items():
            if 'master' in item and self.effective(id).get(k)==v:continue
            if k=='pose' and 'master' in item:
                x,y,w,h,ang=self.get(item['master'])['pose']
                item['pose_offset']=[v[0]+x,v[1]-y,v[2]/w,v[3]/h,v[4]+ang]
                item.get('local',{}).pop('pose',None)
                continue
            dest=item.setdefault('local',{}) if 'master' in item and k not in ('visible','locked') else item
            dest[k]=deepcopy(v)

    def duplicate(self,id,linked=False):
        item=self.effective(id)
        item['id']=uid()
        item['locked']=False
        if linked: item['master']=self.get(id).get('master',id)
        self.state['layers'].append(item)
        return item['id']

    def unlink(self,id):
        item=self.get(id)
        if item['locked']: raise ValueError('Calque verrouillé')
        resolved=self.effective(id)
        item.clear()
        item.update(resolved)

    def delete(self,id):
        item=self.get(id)
        if item['locked']: raise ValueError('Calque verrouillé')
        for child in list(self.state['layers']):
            if child.get('master')==id:self.unlink(child['id'])
        self.state['layers'].remove(item)

    def order(self,id,offset):
        item=self.get(id)
        if item['locked']:raise ValueError('Calque verrouillé')
        layers=self.state['layers']
        index=layers.index(item)
        layers.pop(index)
        layers.insert(max(0,index+offset),item)

    def history(self,redo=False):
        src,dest=(self.future,self.past) if redo else (self.past,self.future)
        if src:dest.append(self.state);self.state=src.pop()

    def save(self,path):
        path=Path(path)
        tmp=path.with_name(path.name+'.'+uid()+'.tmp')
        tmp.write_text(json.dumps(self.state,ensure_ascii=False),encoding='utf-8')
        os.replace(tmp,path)

    @classmethod
    def load(cls,path):
        state=json.loads(Path(path).read_text(encoding='utf-8'))
        if state['version']!=1:raise ValueError('Version de document inconnue')
        for key,a in state['assets'].items():
            if hashlib.sha256(base64.b64decode(a['bytes'],validate=True)).hexdigest()!=key:raise ValueError('Source altérée')
        return cls(state)

