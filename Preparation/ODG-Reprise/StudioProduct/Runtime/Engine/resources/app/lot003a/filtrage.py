"""Sonde du filtrage sur les lèvres GT et d'une marge explicitement autorisée."""
import numpy as np
from scene import model,lips
from engine import SceneIndex,Canvas
from banc import save


def filtered(c,level):
    a=c.scene.atlas
    owner=c.owners()
    rgba=c.image.view(np.uint8).reshape(c.h,c.w,4)
    colors=[]; isolated=[]; weights=[]; foreign=[];protected=[]
    pairs=[r for r in a.records if r['type']=='couture' and r['etat']=='vert']
    factor=2**level
    for side in ('a','b'):
        edges=np.array([r[side] for r in pairs])
        island=a.islands[edges//3,None]
        uv=np.array([lips(a.s.uv,e) for e in edges])
        if side=='b': uv=uv[:,::-1]
        q=(uv[:,:1]+(uv[:,1:]-uv[:,:1])*np.linspace(.1,.9,9)[None,:,None])*[c.w/factor,c.h/factor]-.5
        lo=np.floor(q).astype(int); frac=q-lo
        total=np.zeros(q.shape[:2]+(3,));own=np.zeros_like(total)
        coverage=np.zeros(q.shape[:2]);other=np.zeros_like(coverage);mask=np.zeros_like(coverage)
        for dy in (0,1):
            for dx in (0,1):
                bilinear=(frac[:,:,0] if dx else 1-frac[:,:,0])*(frac[:,:,1] if dy else 1-frac[:,:,1])
                for oy in range(factor):
                    for ox in range(factor):
                        x=np.clip((lo[:,:,0]+dx)*factor+ox,0,c.w-1)
                        y=np.clip((lo[:,:,1]+dy)*factor+oy,0,c.h-1)
                        f=owner[y,x]
                        same=(f>=0)&(a.islands[np.maximum(f,0)]==island)
                        w=bilinear/factor**2
                        value=rgba[y,x,:3]*w[:,:,None]
                        total+=value;own+=value*same[:,:,None];coverage+=w*same
                        other+=w*((f>=0)&~same);mask+=w*(c.mask[y,x]!=0)
        colors.append(total);isolated.append(own/np.maximum(coverage[:,:,None],1e-14))
        weights.append(coverage);foreign.append(other);protected.append(mask)
    use=(weights[0]>.25)&(weights[1]>.25)
    def error(side): return float(np.abs(side[0][use]-side[1][use]).mean())
    return dict(abscisses=int(use.sum()),erreur_rgb_moyenne_lineaire=error(colors),
                erreur_rgb_moyenne_renormalisee_meme_ilot=error(isolated),
                abscisses_avec_autre_ilot_visible=int(np.sum(use & (np.maximum(*foreign)>1e-10))),
                abscisses_avec_protection=int(np.sum(use & (np.maximum(*protected)>1e-10))))


def main():
    a,o,k,_=model()
    idx=SceneIndex(a,o,k)
    result={}
    for n in (512,4096):
        c=Canvas(idx,n,n)
        c.render('panneaux')
        result[str(n)]={str(level):filtered(c,level) for level in (0,1)}
    # Simulation d'une marge explicitement réservée: un seul donneur à distance
    # un, aucune propagation itérative, aucun donneur ambigu ou texel protégé.
    islands=np.array([1,0,0,1,0,2,0,0,2])
    allow=np.array([0,1,1,0,1,0,0,1,0],bool)
    protect=np.array([0,0,1,0,0,0,0,0,0],bool)
    output=islands.copy()
    for x in np.flatnonzero(allow & ~protect):
        donors=set(islands[max(0,x-1):x+2])-{0}
        if len(donors)==1: output[x]=donors.pop()
    assert output.tolist()==[1,1,0,1,0,2,0,2,2]
    result['marge_synthetique']=dict(entree=islands.tolist(),sortie=output.tolist(),pixels_etendus=2,
                                   pixels_proteges_changes=0,ambigus_changes=0)
    save('filtrage.json',result)
if __name__=='__main__': main()

