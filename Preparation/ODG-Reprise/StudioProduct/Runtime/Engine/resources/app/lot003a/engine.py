import ctypes as C
import math
import os
import time
import numpy as np
from scene import HERE, MOTIFS

_dll_dir=os.add_dll_directory(str(HERE.parent/'python'))
native=C.CDLL(str(HERE/'cpu.dll'))
ptr=C.c_void_p
native.prepare.argtypes=[C.c_int]*3+[ptr]*10+[C.c_int]
native.render.argtypes=[C.c_int]*4+[ptr]*6+[C.c_int]*2
for f in (native.read_rgba,native.write_rgba):
    f.argtypes=[C.c_char_p,C.c_int,C.c_int,ptr]
    f.restype=C.c_int


def png(path,rgba,write):
    h,w=rgba.shape
    fn=native.write_rgba if write else native.read_rgba
    if not fn(os.fsencode(path),w,h,rgba.ctypes.data):
        raise ValueError(f'PNG incompatible ou inaccessible: {path}')


def grid_index(tris,cols,rows,valid):
    """CSR: listes triées des faces traversant le rectangle de chaque cellule."""
    dims=np.array([cols,rows])
    lo=np.clip(np.floor(tris.min(1)*dims-1e-10).astype(int),0,dims-1)
    hi=np.clip(np.floor(tris.max(1)*dims+1e-10).astype(int),0,dims-1)
    sizes=(hi-lo+1)
    counts=sizes.prod(1)*valid
    face=np.repeat(np.arange(len(tris),dtype=np.int32),counts)
    local=np.arange(len(face))-np.repeat(np.cumsum(counts)-counts,counts)
    keys=(lo[face,1]+local//sizes[face,0])*cols+lo[face,0]+local%sizes[face,0]
    order=keys.argsort(kind='stable')
    offsets=np.r_[0,np.cumsum(np.bincount(keys,minlength=cols*rows))].astype(np.int32)
    return offsets,face[order],keys,face


def affine(tri):
    d1,d2=(tri[:,1:]-tri[:,:1]).transpose(1,0,2)
    det=d1[:,0]*d2[:,1]-d1[:,1]*d2[:,0]
    valid=np.abs(det)>1e-14
    divisor=np.where(valid,det,1)
    return np.column_stack((tri[:,0],d2[:,1]/divisor,-d2[:,0]/divisor,-d1[:,1]/divisor,d1[:,0]/divisor)),valid


class SceneIndex:
    def __init__(self,atlas,others,seed,grid=128):
        self.atlas=atlas
        self.grid=grid
        s=atlas.s
        scene=np.concatenate((s.xyz,others))
        self.low=s.xyz[atlas.parts==atlas.parts[seed],:,:2].min((0,1))
        self.span=np.maximum(s.xyz[atlas.parts==atlas.parts[seed],:,:2].max((0,1))-self.low,1e-8)
        world=scene[:,:,:2]
        low=world.min((0,1))
        inv=1/np.maximum(np.ptp(world,axis=(0,1)),1e-12)
        self.bounds=np.r_[low,inv]
        xy,valid=affine(world)
        z=scene[:,:,2]
        self.xy=np.column_stack((xy,z.max(1),z[:,1]-z[:,0],z[:,2]-z[:,0]))
        self.zo,self.zi,_,_=grid_index((world-low)*inv,grid,grid,valid)
        uv,valid=affine(s.uv)
        self.uv=np.column_stack((uv,s.xyz[:,0],s.xyz[:,1]-s.xyz[:,0],s.xyz[:,2]-s.xyz[:,0]))
        self.uo,self.ui,_,_=grid_index(s.uv,grid,grid,valid)
        self.flags=np.where(atlas.parts!=atlas.parts[seed],-1,atlas.normal[:,2]>1e-6).astype(np.int32)
        if atlas.blocked: self.flags[list(atlas.blocked)]=-1


class Canvas:
    def __init__(self,scene,width,height,device=None,threads=8,mask=None,base=None):
        self.scene=scene
        self.w,self.h=width,height
        self.device=device
        self.threads=threads
        if mask is None:
            mask=np.zeros((height,width),np.uint8)
            mask[height//2-height//256:height//2+height//256]=1
        self.mask=np.ascontiguousarray(mask!=0,np.uint8)
        self.base=np.full((height,width),0xff62534c,np.uint32) if base is None else np.ascontiguousarray(base,np.uint32)
        if self.mask.shape!=self.base.shape or self.base.shape!=(height,width): raise ValueError('Dimensions du document')
        self.image=self.base.copy()
        self.owner=np.empty((height,width),np.int32)
        self.previous=None
        cols,rows=(width+15)//16,(height+15)//16
        self.tiles=np.arange(cols*rows,dtype=np.int32)
        # Emprises monde conservatrices par tuile UV. Une rotation reste affine.
        s=scene.atlas.s
        _,_,keys,faces=grid_index(s.uv*[width/(16*cols),height/(16*rows)],cols,rows,scene.flags>0)
        xy=s.xyz[:,:,:2]
        self.lo=np.full((len(self.tiles),2),np.inf)
        self.hi=np.full_like(self.lo,-np.inf)
        np.minimum.at(self.lo,keys,xy.min(1)[faces])
        np.maximum.at(self.hi,keys,xy.max(1)[faces])
        self.occupied=np.isfinite(self.lo[:,0])
        self.lo[~self.occupied]=0
        self.hi[~self.occupied]=0
        args=[scene.uo,scene.ui,scene.zo,scene.zi,scene.uv,scene.xy,scene.flags,self.mask,scene.bounds,self.owner]
        self.kernel_ms=0.
        if device:
            self.data=[device.buffer(a,i!=9) for i,a in enumerate(args)]
            self.gbase=device.buffer(self.base)
            self.gimage=device.buffer(self.image)
            self.gtiles=device.buffer(self.tiles)
            self.gtransform=device.buffer(np.empty(6),False)
        else:
            self.data=[a.ctypes.data for a in args]
        self.prepare()

    def prepare(self):
        if self.device:
            self.kernel_ms=self.device.run('prepare',self.w*self.h,self.w,self.h,self.scene.grid,*self.data)
        else:
            native.prepare(self.w,self.h,self.scene.grid,*self.data,self.threads)

    def transform(self,dx,dy,angle,scale):
        if not all(map(math.isfinite,(dx,dy,angle,scale))) or scale<=0:
            raise ValueError('Pose finie et échelle positive attendues')
        c,s=math.cos(angle)/scale, math.sin(angle)/scale
        mat=np.array([[c,s],[-s,c]])
        center=np.array([.5+dx,.5+dy])
        linear=mat/self.scene.span
        return np.ascontiguousarray(np.column_stack((linear,.5-mat@center-linear@self.scene.low)).ravel())

    def footprint(self,motif,t):
        bounds={0:(.445,.555),1:(.275,.725),2:(.24,.76),4:(-.0,.86)}
        if motif not in bounds: return self.occupied
        # The chevrons extend indefinitely towards negative y.
        lower,upper=bounds[motif]
        if motif==4: lower=-np.inf
        # Include subtexel samples at UV borders by expanding the dirty bounds
        # separately in high-quality mode (all occupied tiles there).
        a,b=t[3:5]
        left,right=(self.lo,self.hi) if a>=0 else (self.hi,self.lo)
        bottom,top=(self.lo,self.hi) if b>=0 else (self.hi,self.lo)
        low=left[:,0]*a+bottom[:,1]*b+t[5]
        high=right[:,0]*a+top[:,1]*b+t[5]
        return self.occupied & (high>=lower-1e-10) & (low<=upper+1e-10)

    def render(self,name,pose=(0,0,0,1),aa=1,partial=True,read=True):
        motif=MOTIFS.index(name)
        if aa not in (1,2): raise ValueError('Échantillonnage 1 ou 2 par axe')
        transform=self.transform(*pose)
        region=self.footprint(motif,transform) if partial and aa==1 else self.occupied
        dirty=region if self.previous is None else (self.previous|region)
        tiles=self.tiles[dirty] if partial else self.tiles
        self.previous=region
        self.last_tiles=len(tiles)
        self.transfer_ms=0.
        if self.device:
            d=self.device
            start=time.perf_counter()
            d.transfer(self.gtiles,tiles,True)
            d.transfer(self.gtransform,transform,True)
            self.transfer_ms=(time.perf_counter()-start)*1000
            self.kernel_ms=d.run('render',len(tiles)*256,self.w,self.h,motif,aa,self.data[-1],
                                 self.data[4],self.gtransform,self.gbase,self.gimage,self.gtiles)
            if read:
                start=time.perf_counter()
                d.transfer(self.gimage,self.image)
                self.transfer_ms+=(time.perf_counter()-start)*1000
        else:
            native.render(self.w,self.h,motif,aa,self.owner.ctypes.data,self.scene.uv.ctypes.data,
                          transform.ctypes.data,self.base.ctypes.data,self.image.ctypes.data,tiles.ctypes.data,
                          len(tiles),self.threads)
        return self.image

    def owners(self):
        if self.device: self.device.transfer(self.data[-1],self.owner)
        return self.owner

