"""Qualification autonome du moteur ODL. Dimensions en largeur x hauteur."""
import argparse
import gc
import hashlib
import json
import platform
import sys
import time
from pathlib import Path
import numpy as np
from scene import HERE, GLB, MOTIFS, ROOT, model
from engine import Canvas, SceneIndex, png
from metrics import GpuSamples, ram, stats, timed
from opencl import Device
from seams import measure

OUT=HERE/'preuves'
SIZES=((512,512),(1024,1024),(2048,2048),(4096,4096),(4096,6144))
POSE=(.035,-.025,.12,1.08)


def save(name,data):
    OUT.mkdir(exist_ok=True)
    (OUT/name).write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf-8')


def digest(a):
    return hashlib.sha256(memoryview(a)).hexdigest()


def readback(path,canvas):
    png(path,canvas.image,True)
    check=np.empty_like(canvas.image)
    png(path,check,False)
    assert np.array_equal(check,canvas.image),'Différence après relecture RGBA'


def qualify(synthetic,n,sizes,backends):
    label='panneaux' if synthetic else 'gt'
    (atlas,others,seed,sha),total,_=timed(lambda:model(synthetic))
    source=digest(atlas.s.xyz),digest(atlas.s.uv),digest(others)
    index,tindex,_=timed(lambda:SceneIndex(atlas,others,seed))
    summary=dict(modele=label,source=sha,chargement_et_graphe_ms=total,index_ms=tindex,
                 coutures=sum(r['type']=='couture' for r in atlas.records),ilots=len(set(atlas.islands)),
                 versions=dict(python=sys.version.split()[0],numpy=np.__version__,systeme=platform.platform()))
    if not synthetic: assert (summary['coutures'],summary['ilots'])==(727,197)
    device,init_ms,_=timed(Device) if 'gpu' in backends else (None,None,None)
    summary['gpu']=device.name if device else None
    summary['initialisation_opencl_ms']=init_ms
    for w,h in sizes:
        cases={}
        for backend in backends:
            d=device if backend=='gpu' else None
            with GpuSamples() as monitor:
                def make():
                    if d: d.clear()
                    return Canvas(index,w,h,d)
                c=make()
                c.render('panneaux')  # échauffement pour cette taille et ce backend
                prep=[];first=[];complete=[];proc=[];kg=[]
                for _ in range(n):
                    c,t,tc=timed(make)
                    prep.append(t)
                    kp=c.kernel_ms
                    _,tr,cr=timed(lambda:c.render('panneaux'))
                    first.append(tr); complete.append(t+tr); proc.append(tc+cr)
                    if d: kg.append(kp+c.kernel_ms)
                owners=c.owners()
                invalid=(owners>=0)&((index.flags[np.maximum(owners,0)]!=1)|(c.mask!=0))
                assert not invalid.any()
                result=dict(preparation_ms=stats(prep),premiere_projection_ms=stats(first),
                            reconstruction_cache_et_projection_ms=stats(complete),cpu_reconstruction_ms=stats(proc),
                            noyaux_reconstruction_gpu_ms=stats(kg) if d else None,vram_buffers_octets=d.bytes if d else 0,
                            proprietaires_sha256=digest(owners),motifs={})
                del invalid
                for motif in MOTIFS:
                    c.render(motif,partial=False)
                    original=c.image.copy()
                    nb=int(np.count_nonzero(original!=c.base))
                    assert nb and not np.any((original!=c.base)&((owners<0)|(c.mask!=0)))
                    measurements=measure(c,original,detail=(not synthetic and w==512 and motif=='panneaux' and backend=='cpu'))
                    if 'cas' in measurements:
                        save('residus-512.json',measurements)
                        measurements.pop('cas')
                    if not synthetic and w==512:
                        filename='apres' if motif=='panneaux' else motif
                        expected=np.empty_like(original)
                        png(ROOT/'lot002/preuves'/(filename+'.png'),expected,False)
                        assert np.array_equal(expected,original),motif
                    # Mesure aller et retour avec les deux empreintes successives.
                    edits=[]; cpu=[]; copies=[]; kernels=[]; full=[]
                    for _ in range(n):
                        c.render(motif)
                        _,ms,cs=timed(lambda:c.render(motif,POSE))
                        edits.append(ms);cpu.append(cs);copies.append(c.transfer_ms);kernels.append(c.kernel_ms)
                        if not full:
                            edited=c.image.copy()
                            delta=int(np.count_nonzero(original!=edited))
                            edit_hash=digest(edited)
                        else:
                            assert np.array_equal(edited,c.image)
                        _,ms,_=timed(lambda:c.render(motif,POSE,partial=False))
                        full.append(ms)
                        assert np.array_equal(edited,c.image)
                    assert not np.any((c.image!=c.base)&((owners<0)|(c.mask!=0)))
                    result['motifs'][motif]=dict(texels_peints=nb,texels_modifies_deplacement=delta,initial_sha256=digest(original),
                        deplace_sha256=edit_hash,precision=measurements,modification_ms=stats(edits),cpu_ms=stats(cpu),
                        projection_sans_tuiles_sales_ms=stats(full),transferts_ms=stats(copies) if d else None,
                        noyau_gpu_ms=stats(kernels) if d else None)
                    del original,edited
                path=OUT/f'{label}-{w}x{h}-{backend}.png'
                _,result['export_et_relecture_png_ms'],_=timed(lambda:readback(path,c))
                # Garder une seule sortie témoin 4K. Tous les formats ont été relus.
                if (synthetic or (w,h)!=(4096,4096) or backend!=backends[-1]): path.unlink()
                result.update(rgba_relu_identique=True,protection_modifiee=0,hors_perimetre=0,memoire=ram())
            result['nvml']=monitor.result()
            cases[backend]=result
            del c,owners
            if d: d.clear()
            gc.collect()
        if 'cpu' in cases and 'gpu' in cases:
            assert cases['cpu']['proprietaires_sha256']==cases['gpu']['proprietaires_sha256']
            for motif in MOTIFS:
                for key in ('initial_sha256','deplace_sha256'):
                    assert cases['cpu']['motifs'][motif][key]==cases['gpu']['motifs'][motif][key],(label,w,h,motif,key)
        assert source==(digest(atlas.s.xyz),digest(atlas.s.uv),digest(others))
        if not synthetic: assert hashlib.sha256(GLB.read_bytes()).hexdigest()==sha
        save(f'{label}-{w}x{h}.json',dict(**summary,largeur=w,hauteur=h,geometrie_identique=True,resultats=cases))
        print(label,w,h,'OK',flush=True)
    if device: device.close()


def run():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--qualifier',action='store_true')
    p.add_argument('--modele',choices=['gt','panneaux','tous'],default='gt')
    p.add_argument('--glb',type=Path,default=GLB)
    p.add_argument('--corrections',type=Path)
    p.add_argument('--taille',help='largeurxhauteur')
    p.add_argument('--repetitions',type=int,default=5)
    p.add_argument('--backend',choices=['gpu','cpu','auto'],default='auto')
    p.add_argument('--motif',choices=MOTIFS,default='panneaux')
    p.add_argument('--pose',nargs=4,type=float,default=(0,0,0,1),metavar=('DX','DY','RADIANS','ECHELLE'))
    p.add_argument('--aa',type=int,choices=[1,2],default=1)
    p.add_argument('--masque-alpha',type=Path,help='PNG RGBA, alpha non nul protégé')
    p.add_argument('--texture',type=Path,help='Atlas couleur PNG à la résolution de sortie')
    p.add_argument('--sortie',type=Path,default=OUT/'projection.png')
    args=p.parse_args()
    size=tuple(map(int,args.taille.lower().split('x'))) if args.taille else None
    if size and (len(size)!=2 or min(size)<1 or size[0]*size[1]>2**30): p.error('Dimensions invalides')
    OUT.mkdir(exist_ok=True)
    if args.qualifier:
        if args.repetitions<3: p.error('Au moins trois passages')
        for synthetic in ([False,True] if args.modele=='tous' else [args.modele=='panneaux']):
            qualify(synthetic,args.repetitions,[size] if size else SIZES,['cpu','gpu'] if args.backend=='auto' else [args.backend])
        return
    if args.modele=='tous': p.error('--modele tous requiert --qualifier')
    a,o,k,sha=model(args.modele=='panneaux',args.corrections,args.glb)
    d=None
    if args.backend!='cpu':
        try: d=Device()
        except (OSError,RuntimeError):
            if args.backend=='gpu': raise
    w,h=size or (512,512)
    mask=None
    if args.masque_alpha:
        rgba=np.empty((h,w),np.uint32)
        png(args.masque_alpha,rgba,False)
        mask=rgba>>24
    base=None
    if args.texture:
        base=np.empty((h,w),np.uint32)
        png(args.texture,base,False)
    c,prep,_=timed(lambda:Canvas(SceneIndex(a,o,k),w,h,d,mask=mask,base=base))
    _,elapsed,cpu=timed(lambda:c.render(args.motif,args.pose,args.aa))
    readback(args.sortie,c)
    report=dict(source=sha,backend=d.name if d else 'CPU',preparation_ms=prep,projection_ms=elapsed,
                cpu_ms=cpu,texels_modifies=int(np.count_nonzero(c.image!=c.base)),rgba_relu_identique=True)
    args.sortie.with_suffix('.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
    if d: d.close()


if __name__=='__main__': run()

