"""Épreuve indépendante de Blender. Les coordonnées d'entrée sont celles de l'import GLB."""
from pathlib import Path
from types import SimpleNamespace
import json
import sys
import time
import numpy as np
from acquisition import ROOT, OUTPUT, save

sys.path[:0]=[str(ROOT.parent/'lot003b'),str(ROOT.parent/'lot003a'),str(ROOT.parent/'lot002')]
from projectors import projector,visibility
from moteur import Surface
from engine import affine,png
from opencl import Device
from metrics import timed,ram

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

def seams(xyz,uv,size):
    from collections import defaultdict
    groups=defaultdict(list)
    for i,tri in enumerate(np.rint(xyz*1e6).astype(np.int64)):
        for k in range(3):
            a=tuple(tri[k]); b=tuple(tri[(k+1)%3])
            if a!=b: groups[tuple(sorted((a,b)))].append((i,k,a>b))
    gaps=[]; jumps=[]; exterior=ambiguous=0
    parent=list(range(len(xyz)))
    def label(i):
        while parent[i]!=i:
            parent[i]=parent[parent[i]];i=parent[i]
        return i
    for candidates in groups.values():
        if len(candidates)!=2:
            if len(candidates)==1:exterior+=1
            else:ambiguous+=1
            continue
        endpoints=[];coords=[]
        for i,k,reverse in candidates:
            inds=[(k+1)%3,k] if reverse else [k,(k+1)%3]
            endpoints.append(xyz[i,inds]);coords.append(uv[i,inds])
        i,j=(c[0] for c in candidates)
        parent[label(i)]=label(j)
        jump=float(np.linalg.norm(coords[0]-coords[1],axis=1).max()*size)
        if jump>.01:
            gaps.append(float(np.linalg.norm(endpoints[0]-endpoints[1],axis=1).max()))
            jumps.append(jump)
    return dict(composantes_aretes=len({label(i) for i in range(len(xyz))}),coutures_2_levres=len(gaps),
                separation_levres_m_max=max(gaps,default=None),distance_entre_ilots_texels_p50=float(np.median(jumps)) if jumps else None,
                bords_libres=exterior,groupes_non_manifold=ambiguous)

def project_edit(xyz,uv,others,hit,raw,output):
    size=raw.shape[0]
    assert raw.shape==(size,size,4) and np.min(uv)>-1e-6 and np.max(uv)<1.000001
    surface=Surface(xyz,uv,['EXT_BODY']*len(xyz))
    normals=np.cross(xyz[:,1]-xyz[:,0],xyz[:,2]-xyz[:,0])
    areas=np.linalg.norm(normals,axis=1)
    atlas=SimpleNamespace(s=surface,parts=np.zeros(len(xyz),int),
                          normal=normals/np.maximum(areas[:,None],1e-15),blocked=set())
    coverage=occupancy(uv,size)
    mask=np.ascontiguousarray(coverage!=1,np.uint8)
    p=projector(center=hit,distance=8)
    def project(device):
        return visibility(atlas,others,p,[0],mask,device)
    (indices,xy,faces,_,_),wall,cpu=timed(lambda:project(None))
    perf=dict(cpu_mural_ms=wall,cpu_processus_ms=cpu)
    device=None
    try:
        device=Device()
        (gi,gxy,gf,mem,kernel),gpuwall,_=timed(lambda:project(device))
        assert np.array_equal(gi,indices) and np.array_equal(gf,faces) and np.allclose(xy,gxy,atol=1e-9,rtol=0)
        perf.update(gpu=device.name,gpu_noyau_ms=kernel,gpu_mural_ms=gpuwall,gpu_tampons_octets=mem,divergences_cpu_gpu=0)
    except (OSError,RuntimeError) as error:
        perf['gpu_indisponible']=str(error)
    finally:
        if device is not None:device.close()
    # La cible est le point touché par le rayon 3D de la scène, dans le repère du projecteur.
    cx=xy[:,0];cy=xy[:,1]  # origine du projecteur alignée sur le clic
    local=cx-.27*cy
    selected=(np.abs(cy)<.37)&((np.abs(local+.14)<.055)|(np.abs(local-.13)<.075))
    ids=indices[selected]
    assert len(ids)>100 and np.all(coverage.ravel()[ids]==1)
    modified=raw.copy().reshape(-1,4)
    modified[ids,:3]=np.where((local[selected]<0)[:,None],[[22,24,28]],[[76,83,91]])
    modified=modified.reshape(raw.shape)
    image=modified.view(np.uint32).reshape(size,size)
    target=output/'BODY_D-candidate.png'
    png(target,image,True)
    check=np.empty_like(image)
    png(target,check,False)
    assert np.array_equal(check,image)
    diff=np.any(raw!=modified,axis=2)
    assert np.array_equal(raw[:,:,3],modified[:,:,3]) and not diff[mask.astype(bool)].any()
    # Retour 3D -> barycentriques -> texel comparé au centre du texel du moteur.
    f=faces[selected];points=xy[selected]+np.array(hit[:2])
    matrix,valid=affine(xyz[f,:,:2])
    delta=points-matrix[:,:2]
    b=(delta*matrix[:,2:4]).sum(1);c=(delta*matrix[:,4:6]).sum(1)
    mapped=(uv[f,0]+b[:,None]*(uv[f,1]-uv[f,0])+c[:,None]*(uv[f,2]-uv[f,0]))*size
    err=np.linalg.norm(mapped-np.column_stack((ids%size+.5,ids//size+.5)),axis=1)
    assert valid.all() and err.max()<1e-4
    stats=dict(dimensions=list(raw.shape[:2]),triangles_body=len(xyz),triangles_occultants=len(others),
               aire_body_m2=float(areas.sum()/2),etendue_body_m=np.ptp(xyz,axis=(0,1)).tolist(),
               texels_vides=int((coverage==0).sum()),texels_uniques=int((coverage==1).sum()),
               texels_ambigus=int((coverage>1).sum()),texels_uniques_visibles_dessus=len(indices),
               texels_uniques_hors_vue=int((coverage==1).sum()-len(indices)),impact_3d_m=hit.tolist(),
               texels_modifies=int(diff.sum()),faces_decorees=len(np.unique(f)),pixels_proteges_modifies=int(diff[coverage!=1].sum()),
               erreur_retour_texel_max=float(err.max()),erreur_retour_texel_p95=float(np.percentile(err,95)),
               relecture_png_divergences=0,alpha_modifie=0, performances=perf,ram=ram(),raccords=seams(xyz,uv,size))
    save(output/'projection.json',stats)
    return target

