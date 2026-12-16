"""Triangles en coordonnées monde, UV par coin, identifiant de panneau par face."""
import itertools
from collections import defaultdict
from dataclasses import dataclass
import numpy as np


@dataclass
class Surface:
    xyz: np.ndarray
    uv: np.ndarray
    panels: list

    def __post_init__(self):
        self.xyz = np.asarray(self.xyz, float)
        self.uv = np.asarray(self.uv, float)
        if self.xyz.shape != (len(self.panels), 3, 3) or self.uv.shape != (len(self.panels), 3, 2):
            raise ValueError("Un triangle et trois UV attendus par face")
        if not np.isfinite(self.xyz).all() or not np.isfinite(self.uv).all():
            raise ValueError("Coordonnées non finies")


def lips(array, e):
    f, k = divmod(e, 3)
    return array[f, [k, (k+1)%3]]


def components(n, pairs):
    graph = [set() for _ in range(n)]
    for a,b in pairs:
        graph[a].add(b)
        graph[b].add(a)
    labels = np.full(n,-1)
    for i in range(n):
        if labels[i] >= 0:
            continue
        stack = [i]
        labels[i] = i
        while stack:
            for j in graph[stack.pop()]:
                if labels[j] < 0:
                    labels[j] = i
                    stack.append(j)
    return labels, graph


def bins(lo, hi, step):
    return itertools.product(*(range(a,b+1) for a,b in zip(np.floor(lo/step).astype(int),np.floor(hi/step).astype(int))))


def overlaps(uv):
    """Séparation sur les normales des six côtés. Un côté partagé a une aire commune nulle."""
    grid = defaultdict(list)
    result = []
    for i,t in enumerate(uv):
        if abs(np.cross(t[1]-t[0],t[2]-t[0])) < 1e-14:
            continue
        keys = list(bins(t.min(0),t.max(0),1/64))
        candidates = sorted({j for k in keys for j in grid[k]})
        if candidates:
            other = uv[candidates]
            sides = np.concatenate((np.broadcast_to(np.roll(t,1,axis=0)-t,other.shape),
                                    np.roll(other,1,axis=1)-other),axis=1)
            axes = sides[:,:,[1,0]] * [-1,1]
            a = np.einsum('ki,nji->nkj',t,axes)
            b = np.einsum('nki,nji->nkj',other,axes)
            extent = np.minimum(a.max(1),b.max(1))-np.maximum(a.min(1),b.min(1))
            for idx in np.where((extent > 1e-10*np.linalg.norm(axes,axis=2)).all(1))[0]:
                result.append((candidates[idx],i))
        for k in keys:
            grid[k].append(i)
    return result


class Atlas:
    def __init__(self, surface, size, gap=.025, epsilon=1e-6):
        self.s = s = surface
        self.size = size
        self.gap = gap
        self.eps = epsilon
        self.records = []
        self.edges = np.stack((s.xyz,np.roll(s.xyz,-1,axis=1)),axis=2).reshape(-1,2,3)
        normal = np.cross(s.xyz[:,1]-s.xyz[:,0],s.xyz[:,2]-s.xyz[:,0])
        self.normal = normal/np.maximum(np.linalg.norm(normal,axis=1)[:,None],1e-30)
        uv_area = np.cross(s.uv[:,1]-s.uv[:,0],s.uv[:,2]-s.uv[:,0])
        self.mirror = np.sign(uv_area)
        world_area = np.linalg.norm(normal, axis=1)
        self.texels_per_area = np.divide(abs(uv_area) * size**2, world_area,
                                         out=np.zeros_like(world_area), where=world_area>0)
        self.overlaps = overlaps(s.uv)
        self.blocked = set(itertools.chain.from_iterable(self.overlaps))
        self.blocked.update(np.where(self.mirror==0)[0].tolist())
        self.blocked.update(np.flatnonzero(world_area==0).tolist())
        mids = self.edges.mean(1)
        grid = defaultdict(list)
        for e, p in enumerate(mids):
            grid[tuple(np.floor(p/gap).astype(int))].append(e)
        choices = defaultdict(list)
        for e,p in enumerate(mids):
            nearby = [j for k in bins(p-gap,p+gap,gap) for j in grid[k] if j>e and j//3 != e//3]
            if not nearby:
                continue
            other = self.edges[nearby]
            for_rev = np.linalg.norm(other[:,::-1]-self.edges[e],axis=2).max(1)
            for_same = np.linalg.norm(other-self.edges[e],axis=2).max(1)
            errors = np.minimum(for_rev,for_same)
            for idx in np.where(errors<=gap)[0]:
                j = nearby[idx]
                reverse = bool(for_rev[idx] <= for_same[idx])
                choices[e].append((j,reverse,float(errors[idx])))
                choices[j].append((e,reverse,float(errors[idx])))
        self.candidates = choices
        for e in range(len(self.edges)):
            options = choices[e]
            # Exact mates take precedence over other nearby short edges.
            exact = [o for o in options if o[2]<=epsilon]
            for j,reverse,d in exact or options:
                if j<=e:
                    continue
                opposite = [o for o in choices[j] if o[2]<=epsilon]
                if not exact and opposite:
                    continue
                a,b = e//3,j//3
                ambiguous = len(exact or options)>1 or len(opposite or choices[j])>1
                uv1,uv2 = lips(s.uv,e), lips(s.uv,j)[::-1 if reverse else 1]
                err = np.linalg.norm(uv1-uv2,axis=1).max()*size
                d1,d2 = np.linalg.norm(uv1[1]-uv1[0]),np.linalg.norm(uv2[1]-uv2[0])
                different = s.panels[a]!=s.panels[b]
                if not reverse or self.normal[a]@self.normal[b]<.35:
                    kind="voisine"
                elif d>epsilon:
                    kind="espace"
                elif different:
                    kind="panneaux"
                else:
                    kind="couture" if err>.001 else "continue"
                status = "rouge" if kind=="voisine" else "orange" if ambiguous or kind in ("panneaux","espace") or a in self.blocked or b in self.blocked else "vert"
                self.records.append(dict(a=e,b=j,type=kind,etat=status,ambigu=ambiguous,
                     distance=d,ecart_atlas_px=float(err),inverse=bool(self.mirror[a]!=self.mirror[b]),
                     densites_surfaciques_texels_par_unite2=self.texels_per_area[[a,b]].tolist(),
                     densites_px_unite=[float(l*size/max(np.linalg.norm(side[1]-side[0]),1e-30))
                                        for l,side in zip((d1,d2),(self.edges[e],self.edges[j]))]))
        used={r[k] for r in self.records for k in ('a','b')}
        self.records.extend(dict(a=e,b=None,type="frontiere",etat="rouge") for e in range(len(self.edges)) if e not in used)
        self.rebuild()

    def rebuild(self):
        valid=[r for r in self.records if r['etat']=='vert']
        self.islands,_=components(len(self.s.xyz),[(r['a']//3,r['b']//3) for r in valid if r['type']=='continue'])
        self.parts,self.graph=components(len(self.s.xyz),[(r['a']//3,r['b']//3) for r in valid])

    def correct(self,index,accept):
        r=self.records[index]
        if accept and (r['b'] is None or r['type']=='voisine' or any(e//3 in self.blocked for e in (r['a'],r['b']))):
            raise ValueError("Paire absente, incompatible ou UV en conflit")
        if accept:
            ends={r['a'],r['b']}
            for other in self.records:
                if ends.intersection((other['a'],other['b'])):
                    other['etat']='rouge'
        r['etat']='vert' if accept else 'rouge'
        self.rebuild()

