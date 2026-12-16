from copy import deepcopy
import hashlib,json,subprocess,time
import numpy as np
from propositions import OUT,PROJECTS,svg,SPORT,BIN
from studio import Studio,fresh,encoded
from document import Document,layer
from projectors import model,projector,visibility,VIEWS,frame
from engine import SceneIndex,Canvas,png
from scene import ROOT,lips
from diagnostic import multiple_cover
from metrics import stats,timed,ram,GpuSamples
from graphics import decode,sample

def save(name,value):
    (OUT/name).write_text(json.dumps(value,indent=2,ensure_ascii=False),encoding='utf-8')
def h(a):return hashlib.sha256(a.tobytes()).hexdigest()

def validate():
    data=model();a,o,k,sha=data
    original=h(a.s.xyz),h(a.s.uv),h(o)
    d=fresh(a,sha,256)
    seeds=np.unique(a.parts,return_index=True)[1].tolist()
    src=d.asset('svg',svg(100,100,'<rect width="100" height="100" fill="#ec4056"/>'))
    l=layer(src,projector(),k);l.update(pose=[0,0,9,9,0],scope=seeds)
    d.state['layers'].append(l)
    s=Studio(d,data);id=l['id']
    views={}
    for name in [*VIEWS,'libre','normale','perspective']:
        normal=a.normal[k] if name=='normale' else (1,-2,2)
        p=projector(name) if name in VIEWS else projector(direction=normal,center=a.s.xyz[k].mean(0) if name=='normale' else (0,0,.5),perspective=name=='perspective')
        d.change(id,projector=p)
        im=s.render();idx,xy,faces=s.map(d.effective(id))
        allowed=np.zeros(s.mask.size,bool);allowed[idx]=True
        changed=np.any(im!=d.state['base'],axis=2).ravel()
        assert changed.any() and not (changed&~allowed).any() and not changed[s.mask.ravel()!=0].any()
        views[name]=dict(texels=int(changed.sum()),faces=len(np.unique(faces)),image=h(im))
    initial=h(s.render())
    with d.edit():
        second=d.duplicate(id,True)
        d.change(id,opacity=.4);d.change(second,pose=[0,0,1.3,1,.1])
    modified=h(s.render());assert modified!=initial and d.effective(second)['opacity']==.4
    d.history();assert h(s.render())==initial
    d.history(True);assert h(s.render())==modified
    before=d.effective(second)['pose']
    master=list(d.get(id)['pose']);master[0]+=.125;d.change(id,pose=master)
    assert np.isclose(d.effective(second)['pose'][0],before[0]-.125)
    d.unlink(second);d.change(id,opacity=.8);assert d.effective(second)['opacity']==.4
    d.change(second,locked=True)
    try:d.delete(second)
    except ValueError:pass
    else:raise AssertionError('Verrou ignoré')
    d.change(second,locked=False);d.order(second,-1);s.render()
    mask=np.zeros(s.mask.shape,np.uint8);mask[:128]=1
    d.change(id,mask=encoded(np.packbits(mask)));d.change(second,visible=False)
    assert (s.render()[:128]==d.state['base']).all()
    d.delete(second)
    s.close()
    # Oracle perspective analytique: panneau plan z=0, occultant horizontal z=.1.
    aa,oo,seed,_=model(True);p=projector(direction=(.18,.12,1),center=(.5,.5,0),distance=2,perspective=True)
    empty=np.zeros((192,192),np.uint8)
    idx,_,faces,*_=visibility(aa,oo,p,[0],empty,None)
    owner=np.full(empty.size,-1);owner[idx]=faces
    from protection import triangle_samples
    from projection import bary
    verified=hidden=0
    for f,tri in enumerate(aa.s.uv):
        x,y,b=triangle_samples(tri,192);world=b@aa.s.xyz[f]
        origin=np.asarray(p['origin'])
        t=(oo[0,0,2]-origin[2])/(world[:,2]-origin[2])
        hit=origin+(world-origin)*t[:,None]
        occluded=(bary(hit[:,:2],oo[0,:,:2])>=-1e-9).all(1)
        assert np.array_equal(owner[y*192+x],np.where(occluded,-1,f))
        verified+=len(x);hidden+=int(occluded.sum())
    # Deux panneaux associés, puis décision retirée et recalcul du cache.
    synthetic=fresh(aa,'synthetique',192)
    source=synthetic.asset('svg',SPORT);item=layer(source,projector(),0)
    item['pose']=[.5,.5,1.8,1.8,0];synthetic.state['layers']=[item]
    ss=Studio(synthetic,(aa,oo,0,'synthetique'),gpu=False);ss.render()
    _,_,fs=ss.map(item);assert set(fs)=={0,1}
    pair=next(i for i,r in enumerate(aa.records) if r['type']=='panneaux')
    synthetic.state['decisions']=[[pair,False]];ss.render();assert set(ss.map(item)[2])=={0}
    edge=np.array([[0,0,0],[1,0,0.]])
    seg=np.array([[[1,0,0],[.8,0,0]],[[.3,0,0],[0,0,0]],[[.8,0,0],[.3,0,0]]])
    assert multiple_cover(edge,seg)==[1,2,0]
    for broken in (seg[:2],seg+[0,.01,0],seg[:,::-1],np.concatenate([seg,seg[:1]])):
        assert multiple_cover(edge,broken) is None
    # Décodages indépendants depuis de vrais conteneurs JPEG et WebP.
    ppm=b'P6\n4 3\n255\n'+bytes([220,40,70])*12
    jpeg=subprocess.run([BIN/'cjpeg.exe'],input=ppm,capture_output=True,check=True).stdout
    import tempfile
    from pathlib import Path
    with tempfile.NamedTemporaryFile(dir=OUT,suffix='.jpg',delete=False) as tmp:tmp.write(jpeg)
    try:
        webp=subprocess.run([BIN/'cwebp.exe','-quiet','-lossless',tmp.name,'-o','-'],capture_output=True,check=True).stdout
    finally:Path(tmp.name).unlink()
    for ext,raw in [('jpeg',jpeg),('webp',webp)]:
        asset=d.asset(ext,raw);img=decode(d.state['assets'][asset],64)
        assert img.shape==(3,4,4) and abs(img[0,0,:3].astype(int)-[220,40,70]).max()<4
        synthetic.change(item['id'],source=synthetic.asset(ext,raw))
        assert np.any(ss.render()!=synthetic.state['base'])
    swatch=np.array([[[255,0,0,0],[0,255,0,128]]],np.uint8)
    mixed=sample(swatch,np.array([.5]),np.array([.5]))[0]
    assert np.allclose(mixed,[0,64/255,0,64/255])
    reopened={}
    for name in ('Sprint-71','Aurel-28'):
        demo=Document.load(PROJECTS/(name+'.odl3b'));st=Studio(demo,data)
        im=st.render();expected=np.empty(st.mask.shape,np.uint32);png(OUT/(name+'.png'),expected,False)
        assert np.array_equal(im.view(np.uint32).reshape(expected.shape),expected)
        reopened[name]=h(im);st.close()
    # Contrôle équivalent 003A sur le même couple.
    canvas=Canvas(SceneIndex(a,o,k),512,512)
    ground=np.empty((512,512),np.uint32);png(ROOT/'lot002/preuves/apres.png',ground,False)
    assert np.array_equal(ground,canvas.render('panneaux'))
    assert original==(h(a.s.xyz),h(a.s.uv),h(o))
    save('recette.json',dict(vues=views,oracle_perspective_centres=verified,oracle_perspective_occultes=hidden,
        glb=sha,geometrie_identique=True,proteges_changes=0,hors_perimetre=0,undo_redo=True,
        calques_masques_verrou_symetrie=True,panneaux_decision_rejouee=True,subdivision_1_vers_3=True,
        jpeg_webp=True,reouverture_rgba=reopened,reference_003a_identique=True))

def perf():
    data=model();a,o,k,sha=data
    report={}
    for n in (1,10,25,50):
        d=fresh(a,sha,512)
        src=d.asset('svg',SPORT)
        for i in range(n):
            l=layer(src,projector(),k);l['pose']=[(i%5-2)*.23,(i%7-3)*.22,1.1,.6,i*11]
            d.state['layers'].append(l)
        with GpuSamples() as monitor:
            s=Studio(d,data);s.render()
            result={}
            for op in ('deplacement','projecteur','composition','svg','hq'):
                times=[];cpus=[];dirty=[];gpu_times=[]
                for repeat in range(4):
                    if op=='deplacement':l['pose'][0]+=.025
                    if op=='projecteur':l['projector']=projector(direction=[.15+repeat*.1,.2,1])
                    if op=='composition':s.layers.clear();s.order=[];s.image[:]=d.state['base']
                    if op=='svg':s.graphics.clear();s.layers.pop(l['id'],None)
                    if op=='hq':
                        for item in d.state['layers']:item['quality']=2
                        s.config=None;s.graphics.clear()
                    prior=s.gpu_ms
                    _,wall,cpu=timed(s.render)
                    if repeat:
                        times.append(wall);cpus.append(cpu);dirty.append(s.last_dirty)
                        gpu_times.append(s.gpu_ms-prior)
                result[op]=dict(mural_ms=stats(times),cpu_ms=stats(cpus),texels_recomposes=dirty,
                                noyau_opencl_ms=stats(gpu_times),memoire=ram(),vram_pic_buffers_octets=s.vram)
            result.update(ram=ram(),vram_buffers_pic=s.vram,noyaux_visibilite_gpu_ms_cumules=s.gpu_ms)
            s.close()
        result['nvml']=monitor.result();report[n]=result
        save('performances.json',report)

if __name__=='__main__':validate();perf()

