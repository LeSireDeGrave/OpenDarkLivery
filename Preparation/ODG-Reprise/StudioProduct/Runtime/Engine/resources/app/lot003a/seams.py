import numpy as np
from scene import lips


def measure(canvas, image, detail=False):
    a=canvas.scene.atlas
    pairs=[r for r in a.records if r['type'] in ('couture','panneaux','espace') and r['etat']=='vert']
    if not pairs:
        return dict(comparables=0,differents=0,max_m=None)
    owner=canvas.owners()
    # Row-major candidate order reproduces the NumPy reference tie-break.
    offsets=np.array([(x,y) for y in range(-2,3) for x in range(-2,3)])
    scale=np.array([canvas.w,canvas.h])
    sample=np.linspace(.1,.9,9)
    sides=[]
    for side in ('a','b'):
        edges=np.array([r[side] for r in pairs])
        f=edges//3
        uv=np.array([lips(a.s.uv,e) for e in edges])*scale
        if side=='b': uv=uv[:,::-1]
        q=uv[:,:1]+sample[None,:,None]*(uv[:,1:]-uv[:,:1])
        pix=np.floor(q[:,:,None,:]).astype(int)+offsets
        x,y=pix[...,0],pix[...,1]
        within=(x>=0)&(x<canvas.w)&(y>=0)&(y<canvas.h)
        x=np.clip(x,0,canvas.w-1);y=np.clip(y,0,canvas.h-1)
        dist=((pix+.5-q[:,:,None,:])**2).sum(3)
        dist[(owner[y,x]!=f[:,None,None])|~within|(image[y,x]==canvas.base[y,x])]=np.inf
        idx=dist.argmin(2)[:,:,None]
        best=np.take_along_axis(dist,idx,2)[:,:,0]
        x=np.take_along_axis(x,idx,2)[:,:,0];y=np.take_along_axis(y,idx,2)[:,:,0]
        t=canvas.scene.uv[f]
        du=(x+.5)/canvas.w-t[:,0,None];dv=(y+.5)/canvas.h-t[:,1,None]
        v=t[:,2,None]*du+t[:,3,None]*dv
        w=t[:,4,None]*du+t[:,5,None]*dv
        world=t[:,None,6:9]+v[:,:,None]*t[:,None,9:12]+w[:,:,None]*t[:,None,12:15]
        sides.append((best<=2.25,image[y,x],world,best))
    left,right=sides
    use=left[0]&right[0]
    diff=use&(left[1]!=right[1])
    err=np.linalg.norm(left[2]-right[2],axis=2)
    densities=[]
    for r in pairs:
        values=[]
        for key in ('a','b'):
            e=r[key]
            length=np.linalg.norm(np.diff(lips(a.s.xyz,e),axis=0))
            values.append(np.linalg.norm(np.diff(lips(a.s.uv,e)*scale,axis=0))/max(length,1e-30))
        densities.append(np.mean(values))
    equivalent=err*np.asarray(densities)[:,None]
    result=dict(comparables=int(use.sum()),differents=int(diff.sum()),max_m=float(err[use].max()) if use.any() else None,
                max_texels_equivalents=float(equivalent[use].max()) if use.any() else None)
    if detail:
        rows=[]
        for i,j in zip(*np.where(diff)):
            r=pairs[i]
            exact=[lips(a.s.xyz,r['a']),lips(a.s.xyz,r['b'])[::-1]]
            phases=[((p[i,j,:2]-canvas.scene.low)/canvas.scene.span)@[9,4.05] for p in (left[2],right[2])]
            rows.append(dict(levres=[r['a'],r['b']],t=float(sample[j]),ecart_geometrie_m=float(np.linalg.norm(exact[0]-exact[1],axis=1).max()),
                             centres_ecart_m=float(err[i,j]),distances_centre_texels=[float(np.sqrt(v[3][i,j])) for v in sides],
                             densites=r['densites_px_unite'],phases=phases,transition=bool(np.floor(phases[0])!=np.floor(phases[1]))))
        result['cas']=rows
    return result

