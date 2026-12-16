from pathlib import Path
import json
import numpy as np
from moteur import Atlas,Surface
from projection import project,residual

OUT=Path(__file__).parent/"preuves"
OUT.mkdir(exist_ok=True)
P=np.array([[[0,0,0],[1,0,0],[0,1,0]],[[1,0,0],[1,1,0],[0,1,0]]],float)
UV=np.array([[[.02,.02],[.46,.02],[.02,.46]],[[.55,.55],[.95,.55],[.95,.95]]])
def build(p=P,uv=UV,panels=('a','a')):
    return Atlas(Surface(p,uv,panels),128)

def main():
    a=build()
    seam=next(r for r in a.records if r['type']=='couture')
    assert seam['etat']=='vert' and a.parts[0]==a.parts[1] and a.islands[0]!=a.islands[1]
    result={'couture':seam,'residu':residual(a,seam)}
    flipped=UV.copy()
    flipped[1,:,0]=1.5-flipped[1,:,0]
    assert next(r for r in build(uv=flipped).records if r['type']=='couture')['inverse']
    rotated=UV.copy()
    rotated[1]= (UV[1]-.75)@np.array([[0,-1],[1,0]])+.75
    rs=next(r for r in build(uv=rotated).records if r['type']=='couture')
    assert rs['etat']=='vert' and not rs['inverse'] and not np.isclose(*rs['densites_px_unite'])
    assert np.allclose(rs['densites_surfaciques_texels_par_unite2'], (128*np.array([.44,.40]))**2)
    panel=build(panels=('gauche','droite'))
    pair=next(i for i,r in enumerate(panel.records) if r['type']=='panneaux')
    assert panel.parts[0]!=panel.parts[1]
    panel.correct(pair,True)
    p=P.copy()
    p[1,:,0]+=.01
    gap=build(p=p,panels=('a','b'))
    assert next(r for r in gap.records if r['type']=='espace')['etat']=='orange'
    wrong=build(p=np.stack((P[0],P[1,::-1])))
    bad=next(i for i,r in enumerate(wrong.records) if r['type']=='voisine')
    try:
        wrong.correct(bad,True)
    except ValueError:
        pass
    else:
        raise AssertionError('Mauvais raccord accepté')
    overlap=build(uv=np.stack((UV[0],UV[0])))
    assert overlap.overlaps==[(0,1)] and overlap.blocked=={0,1}
    three=Atlas(Surface(np.stack((P[0],P[1],P[1])),np.stack((UV[0],UV[1],UV[1]*.25+[0,.5])),['a','b','c']),128)
    alternatives=[i for i,r in enumerate(three.records) if r['a']==1 and r['ambigu']]
    assert len(alternatives)==2
    three.correct(alternatives[1],True)
    assert three.records[alternatives[0]]['etat']=='rouge'
    mask=np.zeros((128,128),bool)
    mask[9:15]=True
    base=np.full((128,128,3),100,np.uint8)
    # Un demi-plan UV indépendant partage la diagonale de 128 centres.
    shared = build(p=P + np.array([[[0,0,0]], [[2,0,0]]]), uv=P[:,:,:2])
    assert not shared.overlaps and shared.parts[0] != shared.parts[1]
    alpha = np.zeros((128,128),np.uint8)
    alpha[0:3] = np.array([1,128,255])[:,None]
    image, owner = project(shared,0,base,alpha,[],'damier')
    y,x = np.indices(alpha.shape)
    forbidden = (x+y>=127) | (alpha!=0)
    assert (owner[forbidden]==-1).all() and np.array_equal(image[forbidden],base[forbidden])
    assert (owner[~forbidden]==0).all()
    result.update(centres_sur_bord_partage_preserves=128, niveaux_alpha_proteges=[1,128,255])
    for name in ['ligne','courbe','bande','damier','logo','panneaux']:
        image,owner=project(panel,0,base,mask,[],name)
        assert set(np.unique(owner))=={-1,0,1} and np.array_equal(image[mask],base[mask])
        result[name]=[int((owner==f).sum()) for f in (0,1)]
    for model,occ,expected in [(gap,[],{0}),(a,P[:1]+[0,0,1],{1}),(overlap,[],set())]:
        _,own=project(model,0,base,mask,occ,'damier')
        assert set(own[own>=0])==expected
    result.update(rotation=True,inversion=True,ambiguite_corrigee=True,occultee_peinte=0,
                  ilot_exclu_peint=0,protection_modifiee=0,paire_incorrecte_refusee=True)
    (OUT/'synthetiques.json').write_text(json.dumps(result,indent=2))
if __name__=='__main__':
    main()

