from pathlib import Path
import numpy as np
from PIL import Image
import sys,json,struct,hashlib
work=Path(sys.argv[1])
app=work/'art/bin/OpenDarkLivery.Candidate/Integration007C/net10.0/Engine/resources/app'
sys.path.insert(0,str(app))
import service as lab
root=work/'mire'
data={}
for f,x,y,dx in [('historique.png',135,188,18),('sansTeinte.png',135,188,18),('corrige.png',135,188,18),('neutre.png',135,188,18),('ODL_007C_MIRE-droite.jpg',242,199,28.4),('ODL_007C_MIRE_BLANC-droite.jpg',242,199,28.4)]:
    a=np.asarray(Image.open(root/f).convert('RGB'))
    scale=a.shape[1]/(800 if f.endswith('png') else 640)
    def sample(i):
        u,v=round((x+i*dx)*scale),round(y*scale)
        return np.median(a[v-5:v+6,u-5:u+6],(0,1)).astype(int).tolist()
    data[f]=[sample(i) for i in range(7)]
src=np.asarray(Image.open(root/'source.png').convert('RGBA'))
data['source']=colors=src[len(src)//2,[int((i+.5)*src.shape[1]/7) for i in range(7)]].tolist()
comp=np.asarray(Image.open(root/'composite.png').convert('RGBA'))
dds=np.asarray(Image.open(root/'BODY_D.dds').convert('RGBA'))
data['composite_et_DDS']=[]
for c in colors:
    hit=(comp==c).all(2)
    data['composite_et_DDS'].append([int(hit.sum()),np.median(dds[hit],0).tolist() if hit.any() else None])
for folder in ('mire','Z27','Formula'):
    for path in (work/folder).glob('*.dds'):
        raw=path.read_bytes()
        h,w,_,_,n=struct.unpack_from('<5I',raw,12)
        codec=raw[84:88]
        if codec==bytes(4) and struct.unpack_from('<I',raw,88)[0]==32:codec=b'BGRA'
        assert codec in (b'DXT1',b'DXT5',b'DXT3',b'BGRA')
        sizes=[((max(1,h>>i)+3)//4)*((max(1,w>>i)+3)//4)*(8 if codec==b'DXT1' else 16) for i in range(max(n,1))]
        if codec==b'BGRA':sizes=[max(1,h>>i)*max(1,w>>i)*4 for i in range(max(n,1))]
        assert len(raw)==sum(sizes)+128
        lab.activate('formula' if folder=='Formula' else 'zhonghua')
        mask=lab.engine.mask[::-1].astype(bool)
        ref=lab.PACK/lab.profile['texture']
        assert raw[:128]==ref.read_bytes()[:128]
        old=np.asarray(Image.open(ref).convert('RGBA'))
        new=np.asarray(Image.open(path).convert('RGBA'))
        assert np.array_equal(old[mask],new[mask]) and np.array_equal(old[:,:,3],new[:,:,3])
        if codec==b'DXT5':
            alpha=lambda raw:np.frombuffer(raw[128:],np.uint8).reshape(-1,16)[:,:8]
            assert np.array_equal(alpha(raw),alpha(ref.read_bytes()))
        data[folder]=dict(protected=int(mask.sum()),protectedChanged=0,alphaChanged=0,modified=int((old!=new).any(2).sum()),codec=codec.decode(),width=w,height=h,mips=sizes,sha=hashlib.sha256(raw).hexdigest())
(work/'verification.json').write_text(json.dumps(data,indent=2))
for k,v in data.items():print(k,v)
