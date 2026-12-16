from copy import deepcopy
import numpy as np
from propositions import OUT,PROJECTS
from studio import Studio,model,fresh
from document import Document
from engine import SceneIndex,Canvas
from projectors import Device
from banc import POSE
from qualifier import save
from metrics import timed,stats,ram

def main():
    data=model();a,o,k,sha=data
    d=Device()
    canvas=Canvas(SceneIndex(a,o,k),4096,4096,d)
    times=[]
    for i in range(4):
        _,ms,_=timed(lambda:canvas.render('panneaux',POSE))
        if i:times.append(ms)
    from scene import ROOT
    from engine import png
    ref=np.empty_like(canvas.image);png(ROOT/'lot003a/preuves/gt-4096x4096-gpu.png',ref,False)
    assert np.array_equal(ref,canvas.image)
    d.close();del canvas,ref
    doc=Document.load(PROJECTS/'Sprint-71.odl3b')
    template=fresh(a,sha,4096)
    # Même garde relative à celle du document 1024, quatre lignes en 4K.
    from studio import encoded
    m=np.zeros((4096,4096),np.uint8);m[2048:2052]=1
    doc.state.update(size=template.state['size'],protected=encoded(np.packbits(m)))
    s=Studio(doc,data)
    im,ms,cpu=timed(s.render)
    assert np.all(im[m!=0]==doc.state['base'])
    # Déplacement d'un logo après calcul de ses coordonnées de surface.
    decal=doc.state['layers'][5];decal['pose'][0]+=.025
    _,edit,_=timed(s.render)
    save('controle-4k.json',dict(reference_003a_rgba_identique=True,projection_003a_ms=stats(times),
         sprint_7_calques_4096_ms=ms,cpu_ms=cpu,deplacement_logo_ms=edit,texels_recomposes=s.last_dirty,
         pic_buffers_gpu_octets=s.vram,ram=ram(),pixels_proteges_changes=0))
    s.close()
if __name__=='__main__':main()

