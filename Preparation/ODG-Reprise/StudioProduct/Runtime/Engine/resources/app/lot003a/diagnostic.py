"""Profil sans modifier le code source du lot 002; comparaisons A/B après échauffement."""
import inspect
import linecache
import sys
import time
from collections import defaultdict
import numpy as np
from banc import OUT, save, digest, POSE
from scene import model, project, Atlas
from engine import SceneIndex, Canvas
from metrics import stats,timed


def profile002(a,o,k):
    src,start=inspect.getsourcelines(project)
    phases=[('n=atlas.size','preparation'),('for f in np.flatnonzero','texels_exclus'),('lo=faces','preparation'),
            ('for i,tri in enumerate','index_occultants'),('output=base.copy','allocations_copies'),
            ('for f in scope','parcours_faces'),('x, y, w = triangle_samples','texels_et_barycentriques_uv'),
            ('surface=w@','interpolation_monde'),('visible,colors=pattern','motif'),('tri=faces','recherche_triangles'),
            ('for j in nearby','occultation'),('weights=bary','barycentriques_occultation'),('if weights is not','occultation'),
            ('output[y[visible]','ecriture_texture')]
    byline={}
    for i,line in enumerate(src,start):
        for prefix,name in phases:
            if line.strip().startswith(prefix): phase=name
        byline[i]=locals().get('phase','preparation')
    sums=defaultdict(int)
    prev=0
    last='preparation'
    def trace(frame,event,arg):
        nonlocal prev,last
        if frame.f_code is not project.__code__: return None
        now=time.perf_counter_ns()
        if prev: sums[last]+=now-prev
        last=byline.get(frame.f_lineno,'preparation')
        prev=now
        return trace
    base=np.full((512,512,3),[76,83,98],np.uint8)
    mask=np.zeros((512,512),bool);mask[254:258]=True
    invoke=lambda:project(a,k,base,mask,o,'panneaux')
    (im,owners),baseline,_=timed(invoke)
    sys.settrace(trace)
    try: result=invoke()
    finally: sys.settrace(None)
    assert np.array_equal(im,result[0])
    return dict(non_instrumente_ms=baseline,profil_instrumente_ms={k:v/1e6 for k,v in sums.items()},
                somme_instrumentee_ms=sum(sums.values())/1e6),owners


def multiple_cover(long_edge,candidates,tol=1e-6):
    """Candidat un-vers-plusieurs, orienté, sans trou ni intervalle double."""
    origin,end=long_edge
    axis=end-origin
    length=np.linalg.norm(axis)
    if length<=tol: return None
    unit=axis/length
    spans=[]
    for i,edge in enumerate(candidates):
        delta=edge-origin
        t=delta@unit
        if np.max(np.linalg.norm(delta-t[:,None]*unit,axis=1))>tol or t[0]<=t[1]+tol: continue
        if t.min() < -tol or t.max()>length+tol: continue
        spans.append((t[1],t[0],i))
    cursor=0
    for lo,hi,_ in sorted(spans):
        if abs(lo-cursor)>tol:return None
        cursor=hi
    return [i for _,_,i in sorted(spans)] if len(spans)>1 and abs(cursor-length)<=tol else None


def main():
    a,o,k,_=model()
    profile,owner=profile002(a,o,k)
    def repeat(fn):
        fn()
        return stats([timed(fn)[1] for _ in range(5)])
    profile['graphe_002_ms']=repeat(lambda:Atlas(a.s,512))
    trials={}
    for grid in (32,128):
        idx=SceneIndex(a,o,k,grid)
        for threads in (1,8):
            c=Canvas(idx,2048,2048,threads=threads)
            trials[f'grille{grid}_threads{threads}']=repeat(c.prepare)
    idx=SceneIndex(a,o,k)
    c=Canvas(idx,512,512)
    assert np.array_equal(c.owners(),owner),'Oracle NumPy pour les propriétaires'
    # Test de suréchantillonnage: oracle 4x4 de la fonction analytique, même
    # propriétaire central, sans modifier la couverture ou ouvrir les bords.
    c.render('panneaux')
    y,x=np.where(owner>=0)
    faces=owner[y,x]
    t=idx.uv[faces]
    palette=np.array([[247,174,42],[19,82,169],[225,49,66],[242,237,211]])
    expected=np.zeros((len(y),3))
    for j in range(4):
        for i in range(4):
            u=(x+(i+.5)/4)/512-t[:,0];v=(y+(j+.5)/4)/512-t[:,1]
            m=t[:,2]*u+t[:,3]*v;n=t[:,4]*u+t[:,5]*v
            xy=(t[:,6:8]+t[:,9:11]*m[:,None]+t[:,12:14]*n[:,None]-idx.low)/idx.span
            expected+=palette[np.floor((xy[:,0]+.45*xy[:,1])*9).astype(int)%4]/16
    aa={}
    for q in (1,2):
        c.render('panneaux',aa=q)
        rgb=c.image.view(np.uint8).reshape(512,512,4)[y,x,:3]
        aa[str(q*q)]=dict(erreur_absolue_moyenne_rgb=float(abs(rgb-expected).mean()),temps_ms=repeat(lambda:c.render('panneaux',aa=q)))
        assert (c.image[owner<0]==c.base[owner<0]).all()
    # Exemple de deux îlots à bords adjacents: le box-filter d'un mip partagé
    # mélange les propriétaires. Une marge candidate doit avoir un seul donneur
    # ET être autorisée. Le fond de la GT n'a aucune autorisation d'écriture.
    labels=np.array([[1,1,2,2],[1,1,2,2]])
    mixed=labels[:,1:3]
    assert set(mixed.ravel())=={1,2}
    strip=np.array([[1,0,2],[1,0,2]])
    ambiguous_margin=(strip[:,1]==0)&(strip[:,0]!=strip[:,2])
    assert ambiguous_margin.all()
    l=np.array([[0,0,0],[1,0,0.]])
    halves=np.array([[[.5,0,0],[0,0,0]],[[1,0,0],[.5,0,0]]])
    assert multiple_cover(l,halves)==[0,1]
    assert multiple_cover(l,halves[:1]) is None and multiple_cover(l,[*halves,halves[0]]) is None
    save('diagnostic.json',dict(reference=profile,comparatif_preparation_2k_ms=trials,aa_vs_oracle_16=aa,
        proprietaires_identiques_numpy=True,mip_2x2_ilots=mixed.tolist(),marge_ambigue_refusee=int(ambiguous_margin.sum()),
        subdivision=dict(couverture_complete=[0,1],trou_refuse=True,double_recouvrement_refuse=True)))
if __name__=='__main__': main()

