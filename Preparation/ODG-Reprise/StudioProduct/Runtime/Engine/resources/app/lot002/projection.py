"""Projection orthographique en coordonnées de surface, visibilité par rayon parallèle."""
from collections import defaultdict
import numpy as np
from moteur import bins
from protection import protected_pixels, triangle_samples


def bary(points,tri):
    basis=(tri[1:]-tri[0]).T
    det=np.linalg.det(basis)
    if abs(det)<1e-14:
        return None
    vw=(points-tri[0])@np.linalg.inv(basis).T
    return np.column_stack((1-vw.sum(1),vw))


def pattern(name, p):
    x,y=p.T
    stripe=np.floor((x+.45*y)*9).astype(int)
    palette=np.array([[247,174,42],[19,82,169],[225,49,66],[242,237,211]],np.uint8)
    color=palette[stripe%4]
    active=np.ones(len(p),bool)
    if name=="ligne":
        active=abs(y-.5)<.055
    elif name=="courbe":
        active=abs(y-.5-.17*np.sin(7*x))<.055
    elif name=="bande":
        active=abs(y-.5)<.26
    elif name=="damier":
        color=palette[((np.floor(x*8)+np.floor(y*8)).astype(int)%2)*2]
    elif name=="logo":
        # Deux chevrons vectoriels, définis par leurs contours analytiques.
        active=(abs(abs(x-.5)+y-.8)<.06)|(abs(abs(x-.5)+y-.59)<.06)
    elif name!="panneaux":
        raise ValueError(name)
    return active,color


def project(atlas,seed,base,mask,occluders,name,axes=np.eye(3)):
    n=atlas.size
    if base.shape!=(n,n,3):
        raise ValueError("Dimensions incompatibles")
    excluded = protected_pixels(mask, n)
    if not 0 <= seed < len(atlas.parts):
        raise ValueError("Face de départ inconnue")
    faces=atlas.s.xyz@axes.T
    scene=np.concatenate([faces,np.asarray(occluders).reshape(-1,3,3)@axes.T])
    scope=np.where(atlas.parts==atlas.parts[seed])[0]
    # Deux îlots peuvent partager des centres de texel sur une arête, sans
    # chevauchement d'aire positive. Réserver aussi les bords hors composante.
    for f in np.flatnonzero(atlas.parts != atlas.parts[seed]):
        x, y, _ = triangle_samples(atlas.s.uv[f], n)
        excluded[y, x] = True
    lo=faces[scope,:,:2].min((0,1))
    span=np.maximum(faces[scope,:,:2].max((0,1))-lo,1e-8)
    step=max(np.ptp(scene[:,:,:2],axis=(0,1)).max()/48,1e-5)
    grid=defaultdict(list)
    for i,tri in enumerate(scene):
        if abs(np.cross(tri[1,:2]-tri[0,:2],tri[2,:2]-tri[0,:2]))<1e-12:
            continue
        for key in bins(tri[:,:2].min(0),tri[:,:2].max(0),step):
            grid[key].append(i)
    output=base.copy()
    owners=np.full((n,n),-1,dtype=int)
    for f in scope:
        if f in atlas.blocked or atlas.normal[f]@axes[2]<=1e-6:
            continue
        x, y, w = triangle_samples(atlas.s.uv[f], n)
        ok = ~excluded[y, x]
        x,y,w=x[ok],y[ok],w[ok]
        if not len(x):
            continue
        surface=w@faces[f]
        visible,colors=pattern(name,(surface[:,:2]-lo)/span)
        # All triangles in the footprint can occlude, even on another panel/material.
        tri=faces[f,:,:2]
        nearby={j for key in bins(tri.min(0),tri.max(0),step) for j in grid[key] if j!=f}
        for j in nearby:
            if not visible.any():
                break
            other=scene[j]
            lower,upper=other.min(0),other.max(0)
            ids=np.flatnonzero(visible & (surface[:,2]<=upper[2]+1e-8) &
                     (surface[:,:2]>=lower[:2]-1e-9).all(1)&(surface[:,:2]<=upper[:2]+1e-9).all(1))
            if len(ids):
                weights=bary(surface[ids,:2],other[:,:2])
                if weights is not None:
                    hidden=(weights>=-1e-9).all(1)&(weights@other[:,2]>surface[ids,2]+1e-8)
                    visible[ids[hidden]]=False
        output[y[visible],x[visible]]=colors[visible]
        owners[y[visible],x[visible]]=f
    return output,owners


def residual(atlas,r):
    """Quantifier chaque lèvre au centre du texel puis revenir dans le repère monde."""
    from moteur import lips
    t=np.linspace(.05,.95,19)[:,None]
    sides=[]
    for e,reverse in [(r['a'],False),(r['b'],True)]:
        uv=lips(atlas.s.uv,e)[::-1 if reverse else 1]
        q=((1-t)*uv[0]+t*uv[1])*atlas.size
        weights=bary((np.floor(q)+.5)/atlas.size,atlas.s.uv[e//3])
        sides.append(weights@atlas.s.xyz[e//3])
    err=np.linalg.norm(sides[0]-sides[1],axis=1)
    return dict(max_unites=float(err.max()),max_texels_equivalents=float(err.max()*np.mean(r['densites_px_unite'])),echantillons=len(t))

