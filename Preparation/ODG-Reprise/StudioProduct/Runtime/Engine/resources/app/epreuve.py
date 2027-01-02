import numpy as np
from engine import affine

def occupancy(uv,size):
    # Comptage sur TOUS les triangles du canal partagé avant tout test de visibilité.
    count=np.zeros((size,size),np.uint16)
    transform,valid=affine(uv)
    for tri,t in zip(uv[valid],transform[valid]):
        lo=np.maximum(0,np.ceil(tri.min(0)*size-.5).astype(int))
        hi=np.minimum(size-1,np.floor(tri.max(0)*size-.5).astype(int))
        if (hi<lo).any(): continue
        x=(np.arange(lo[0],hi[0]+1)+.5)/size-t[0]
        y=(np.arange(lo[1],hi[1]+1)[:,None]+.5)/size-t[1]
        b=t[2]*x+t[3]*y
        c=t[4]*x+t[5]*y
        count[lo[1]:hi[1]+1,lo[0]:hi[0]+1]+=(b>=-1e-12)&(c>=-1e-12)&(b+c<=1+1e-12)
    return count
