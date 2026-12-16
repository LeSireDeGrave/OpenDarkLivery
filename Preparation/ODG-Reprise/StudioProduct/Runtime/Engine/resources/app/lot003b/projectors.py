from copy import copy
from pathlib import Path
import ctypes as C
import sys
import numpy as np
HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(HERE.parent/'lot003a'))
from scene import model,Surface,GLB
from engine import SceneIndex,Canvas,native
from opencl import Device

VIEWS={'dessus':[0,0,1],'dessous':[0,0,-1],'avant':[0,-1,0],'arriere':[0,1,0],'gauche':[1,0,0],'droit':[-1,0,0]}

def projector(view='dessus',direction=None,center=(0,0,.5),distance=6,perspective=False):
    axis=np.asarray(VIEWS[view] if direction is None else direction,float)
    axis/=np.linalg.norm(axis)
    up=[0,1,0] if abs(axis[2])>.95 else [0,0,1]
    return dict(direction=axis.tolist(),up=up,origin=(np.array(center)+distance*axis).tolist(),perspective=perspective,focale=distance)

def frame(p):
    z=np.array(p['direction'],float);z/=np.linalg.norm(z)
    x=np.cross(p['up'],z)
    if np.linalg.norm(x)<1e-10:raise ValueError('Axe vertical parallèle au projecteur')
    x/=np.linalg.norm(x)
    return np.array([x,np.cross(z,x),z])

def visibility(a,others,p,seeds,mask,device):
    axes=frame(p)
    local=(a.s.xyz-p['origin'])@axes.T
    obs=(others-p['origin'])@axes.T
    if local[:,:,2].max()>=-1e-6 or (obs.size and obs[:,:,2].max()>=-1e-6):
        raise ValueError('Reculer le projecteur : son plan origine doit précéder toute la carrosserie')
    normal=a.normal@axes.T
    valid_parts=np.isin(a.parts,a.parts[seeds])
    atlas=copy(a)
    atlas.parts=np.where(valid_parts,0,1)
    atlas.normal=normal.copy()
    perspective=p['perspective']
    def screen(points):
        if not perspective:return points
        depth=-points[:,:,2:]
        if np.any(depth<=1e-6):raise ValueError('Placer le projecteur perspective devant toute la scène')
        return np.concatenate((points[:,:,:2]/depth,1/depth),axis=2)
    atlas.s=Surface(screen(local),a.s.uv,a.s.panels)
    idx=SceneIndex(atlas,screen(obs),seeds[0])
    h,w=mask.shape
    if perspective:
        facing=np.einsum('ij,ij->i',normal,-local[:,0])>1e-6
        idx.flags=np.where(valid_parts,facing,-1).astype(np.int32)
        if a.blocked:idx.flags[list(a.blocked)]=-1
        idx.uv[:,6:]=np.column_stack((local[:,0],local[:,1]-local[:,0],local[:,2]-local[:,0]))
        lib=C.CDLL(str(HERE/'build/perspective.dll'))
        lib.prepare.argtypes=native.prepare.argtypes
        owner=np.empty((h,w),np.int32)
        args=[idx.uo,idx.ui,idx.zo,idx.zi,idx.uv,idx.xy,idx.flags,mask,idx.bounds,owner]
        lib.prepare(w,h,idx.grid,*[arr.ctypes.data for arr in args],8)
        gpu_bytes=0;kernel=0
    else:
        canvas=Canvas(idx,w,h,device,mask=mask)
        owner=canvas.owners()
        gpu_bytes=device.bytes if device else 0
        kernel=canvas.kernel_ms
        if device:device.clear()
    y,x=np.where(owner>=0)
    f=owner[y,x]
    t=idx.uv[f]
    u=(x+.5)/w-t[:,0];v=(y+.5)/h-t[:,1]
    b=t[:,2]*u+t[:,3]*v;c=t[:,4]*u+t[:,5]*v
    points=t[:,6:9]+b[:,None]*t[:,9:12]+c[:,None]*t[:,12:15]
    xy=points[:,:2]
    if perspective:xy=xy*p['focale']/-points[:,2:]
    return y*w+x,xy,f,gpu_bytes,kernel

