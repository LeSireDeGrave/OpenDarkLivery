"""Fonds instrumentés en coordonnées du véhicule. Une seule composition validée par profil."""
import sys
from pathlib import Path
import numpy as np
from PIL import Image
import json
engine=Path(sys.argv[1])
sys.path.insert(0,str(engine))
import service as lab

def prepare(k):
    lab.activate(k)
    a,others,_,_=lab.data
    v=np.concatenate([a.s.xyz.reshape(-1,3),others.reshape(-1,3)])
    low=v.min(0);high=v.max(0)
    print(k,low,high,a.s.xyz.min((0,1)),a.s.xyz.max((0,1)))
    n=lab.size
    result=np.zeros((n,n,4),np.uint8)
    uv=a.s.uv.astype(float)*n
    # Position de chaque texel à partir des trois sommets sur la tuile qualifiée.
    pos=np.zeros((n,n,3),np.float32)
    for tri,points in zip(uv,a.s.xyz):
        p,q,r=tri
        b=q-p;c=r-p
        det=b[0]*c[1]-c[0]*b[1]
        if abs(det)<1e-12:continue
        x0,y0=np.maximum(0,np.floor(tri.min(0))).astype(int)
        x1,y1=np.minimum(n,np.ceil(tri.max(0))).astype(int)
        if x1<=x0 or y1<=y0:continue
        y,x=np.ogrid[y0:y1,x0:x1]
        s=(x+.5-p[0]);t=(y+.5-p[1])
        i=(s*c[1]-t*c[0])/det;j=(t*b[0]-s*b[1])/det
        yy,xx=np.nonzero((i>=-1e-7)&(j>=-1e-7)&(i+j<=1.0000001))
        if len(yy):pos[y0+yy,x0+xx]=points[0]+i[yy,xx,None]*(points[1]-points[0])+j[yy,xx,None]*(points[2]-points[0])
    x,y,z=pos.transpose(2,0,1)
    u=(y-low[1])/(high[1]-low[1]);h=(z-low[2])/(high[2]-low[2]);w=np.abs(x)*2/(high[0]-low[0])
    ink=(9,23,48,255);ice=(249,242,216,255);gold=(255,194,30,255);fire=(252,62,33,255)
    if k=='zhonghua':
        result[:]=(240,53,24,255)
        d=u-h*.24
        result[(d<.32)|(h<.212)]=ink
        for stripe in [.34,.38,.42]:
            result[abs(d-stripe)<.012]=gold
        result[h>.69]=ice
        result[(u>.77)&(w<.24)]=ink
        result[(u>.77)&(abs(w-.257)<.009)]=gold
        result[(h>.219)&(h<.229)]=gold
    else:
        result[:]=ink
        t=w-u*.54
        result[t<.095]=ice
        result[t<.017]=fire
        result[w<.068]=ink
        result[u<.31]=ice
        result[u>.87]=fire
        result[(u>.87)&(w<.069)]=ink
        result[(abs(t-.126)<.008)&(u>.31)&(u<.87)]=fire
    result[lab.engine.mask.astype(bool)]=0
    Image.fromarray(result[::-1]).save(engine/(k+'-design.png'))
    # Repères de visée pour les deux côtés et le dessus.
    for X,Y,Z in ([[.73,.27,.68],[-.73,.27,.68],[0,1.3,1.0]] if k=='zhonghua' else [[.351,-.162,.42],[-.351,-.162,.42],[0,1,.3]]):
        pts=a.s.xyz.mean(1)
        ix=np.argmin(((pts-[X,Y,Z])**2).sum(1));print('witness',pts[ix],a.s.uv[ix].mean(0))
for key in ('zhonghua','formula'):prepare(key)
