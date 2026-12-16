"""Oracles NumPy indépendants, protections et reconstruction intégrale depuis le GLB."""
from copy import copy
import gc
import numpy as np
from banc import OUT, POSE, SIZES, save, digest, readback
from scene import model, project, MOTIFS, ROOT, GLB, Atlas, Surface, P, UV
from engine import Canvas, SceneIndex, png
from opencl import Device
from metrics import stats,timed


def compare_oracle(w,h,synthetic,device):
    a,o,k,_=model(synthetic)
    ix=SceneIndex(a,o,k)
    n=max(w,h)
    rect=copy(a)
    rect.size=n
    rect.s=Surface(a.s.xyz,a.s.uv*[w/n,h/n],a.s.panels)
    mask=np.zeros((n,n),np.uint8)
    mask[h//2-h//256:h//2+h//256]=127
    base=np.full((n,n,3),[76,83,98],np.uint8)
    canvas=Canvas(ix,w,h,device,mask=mask[:h,:w])
    out={}
    for name in (MOTIFS if synthetic else ('panneaux',)):
        (image,owner),ms,_=timed(lambda:project(rect,k,base,mask,o,name))
        rgba=canvas.render(name)
        rgb=rgba.view(np.uint8).reshape(h,w,4)[:,:,:3]
        expected=image[:h,:w]
        color_error=np.any(rgb!=expected,axis=2)
        painted=owner[:h,:w]>=0
        owner_error=(canvas.owners()!=owner[:h,:w]) & painted
        out[name]=dict(rgb_differents=int(color_error.sum()),proprietaires_differents=int(owner_error.sum()),
                       temps_reference_ms=ms)
    return out


def guards(d):
    # Le triangle hors composante partage la diagonale UV du triangle peint.
    s=Surface(P+np.array([[[0,0,0]],[[2,0,0]]]),P[:,:,:2],['a','b'])
    atlas=Atlas(s,128)
    mask=np.zeros((128,128),np.uint8)
    mask[0:3]=np.array([1,128,255])[:,None]
    base=np.arange(128**2,dtype=np.uint32).reshape(128,128)*1234567
    y,x=np.indices(mask.shape)
    excluded=(x+y>=127)|(mask!=0)
    for device in [None,d]:
        c=Canvas(SceneIndex(atlas,np.empty((0,3,3)),0),128,128,device,mask=mask,base=base)
        for q in (1,2):
            c.render('panneaux',POSE,q)
            assert np.array_equal(c.image[excluded],base[excluded])
            assert np.array_equal(c.image>>24,base>>24)
            tmp=OUT/'verification-rgba.png'
            readback(tmp,c)
            tmp.unlink()
        # Sentinelle différente du fond: même une réécriture à valeur de base
        # serait visible sur les coordonnées interdites.
        sentinel=np.uint32(0x136b59ac)
        c.image[excluded]=sentinel
        if device: device.transfer(c.gimage,c.image,True)
        c.render('damier',partial=False)
        assert (c.image[excluded]==sentinel).all()
        if device: device.clear()
    overlapping=Atlas(Surface(P,np.stack((UV[0],UV[0])),['a','a']),128)
    c=Canvas(SceneIndex(overlapping,np.empty((0,3,3)),0),128,128,d,base=base)
    assert np.array_equal(c.render('panneaux'),base)
    d.clear()


def integral(d):
    report={}
    for synthetic in (False,True):
        for w,h in SIZES:
            backends={}
            for gpu in (False,True):
                dev=d if gpu else None
                totals=[];graphs=[];indices=[];preps=[];paints=[]
                for i in range(6):
                    (a,o,k,_),mg,_=timed(lambda:model(synthetic))
                    idx,mi,_=timed(lambda:SceneIndex(a,o,k))
                    c,mp,_=timed(lambda:Canvas(idx,w,h,dev))
                    _,mt,_=timed(lambda:c.render('panneaux',aa=2))
                    if i:
                        totals.append(mg+mi+mp+mt);graphs.append(mg);indices.append(mi);preps.append(mp);paints.append(mt)
                    if dev: dev.clear()
                    del c
                backends['gpu' if gpu else 'cpu']=dict(depuis_source_HQ_ms=stats(totals),chargement_topologie_ms=stats(graphs),
                        index_ms=stats(indices),cache_visibilite_ms=stats(preps),projection_4_echantillons_ms=stats(paints))
            report[('panneaux' if synthetic else 'gt')+f'-{w}x{h}']=backends
            save('reconstructions-integrales.json',report)


def main():
    d=Device()
    guards(d)
    oracle={}
    for label,w,h,synthetic in [('rectangle',192,320,True),('gt_4k',4096,4096,False)]:
        oracle[label]=compare_oracle(w,h,synthetic,d)
        d.clear()
        save('oracles.json',oracle)
        gc.collect()
    integral(d)
    d.close()
    assert all(v['rgb_differents']==0 and v['proprietaires_differents']==0 for group in oracle.values() for v in group.values()),oracle


if __name__=='__main__': main()

