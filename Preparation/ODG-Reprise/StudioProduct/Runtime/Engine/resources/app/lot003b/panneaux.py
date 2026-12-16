"""Sondes régionales sur la GT. Les noms désignent des régions en coordonnées monde."""
import json
import numpy as np
from propositions import OUT,svg
from studio import Studio,fresh,model
from document import layer
from projectors import projector,frame
from scene import lips

def main():
    data=model();a,_,k,sha=data
    d=fresh(a,sha,512)
    src=d.asset('svg',svg(500,100,'<rect x="0" y="12" width="500" height="76" rx="18" fill="#ec6e32"/><path stroke="white" stroke-width="8" d="M0 50H500"/>'))
    l=layer(src,projector(),k);d.state['layers']=[l]
    l['scope']=np.unique(a.parts,return_index=True)[1].tolist()
    s=Studio(d,data);s.render()
    cases=[
        ('capot-aile',(.35,-1.45,.64),(.94,-1.25,.62),(1,-1,2)),
        ('aile-porte',(.96,-1.15,.62),(1.,-.38,.48),(1,-.15,.22)),
        ('porte-panneau-arriere',(1.,.38,.50),(.96,1.10,.64),(1,.1,.25)),
        ('pavillon-montant',(.32,.23,1.08),(.67,.58,.91),(1,.4,2))]
    ans={}
    centers=a.s.xyz.mean(1)
    for name,left,right,axis in cases:
        p=projector(direction=axis)
        l['projector']=p
        indices,xy,owners=s.map(l)
        faces=np.unique(owners)
        picked=[]
        for anchor in (left,right):
            picked.append(int(faces[np.linalg.norm(centers[faces]-anchor,axis=1).argmin()]))
        assert picked[0]!=picked[1]
        ends=np.array([xy[owners==f].mean(0) for f in picked])
        delta=ends[1]-ends[0]
        l['pose']=[*ends.mean(0),np.linalg.norm(delta)+.3,.28,float(np.rad2deg(np.arctan2(delta[1],delta[0])))]
        im=s.render();colored=np.any(im.reshape(-1,4)[indices]!=d.state['base'],axis=1)
        counts=[int((colored&(owners==f)).sum()) for f in picked]
        assert min(counts)>0
        ans[name]=dict(faces=picked,centres_m=centers[picked].tolist(),ilots=a.islands[picked].tolist(),texels_peints=counts)
    # Centre du logo exactement sur une couture visible validée du capot.
    p=projector(direction=(.35,-.3,1));l['projector']=p
    indices,xy,owners=s.map(l)
    visible=set(owners)
    pairs=[r for r in a.records if r['type']=='couture' and r['etat']=='vert' and all(r[k]//3 in visible for k in ('a','b'))]
    r=min(pairs,key=lambda r:np.linalg.norm(lips(a.s.xyz,r['a']).mean(0)-[.4,-1.4,.65]))
    center=frame(p)@(lips(a.s.xyz,r['a']).mean(0)-p['origin'])
    l['pose']=[*center[:2],1,.5,0]
    l['source']=d.asset('svg',svg(180,120,'<path fill="#f3edc6" d="M0 60L90 0 180 60 90 120Z"/><circle cx="90" cy="60" r="20" fill="#732147"/>'))
    colored=np.any(s.render().reshape(-1,4)[indices]!=d.state['base'],axis=1)
    fs=[r[key]//3 for key in ('a','b')]
    counts=[int((colored&(owners==f)).sum()) for f in fs]
    assert min(counts)>0 and a.islands[fs[0]]!=a.islands[fs[1]]
    ans['logo_couture']=dict(faces=fs,ilots=a.islands[fs].tolist(),texels_peints=counts)
    (OUT/'raccords-gt.json').write_text(json.dumps(ans,indent=2))
    s.close()
if __name__=='__main__':main()

