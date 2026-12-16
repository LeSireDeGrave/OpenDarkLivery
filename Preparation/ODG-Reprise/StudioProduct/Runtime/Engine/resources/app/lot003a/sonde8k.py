"""Essai exploratoire en mémoire après la recette 4K. Aucun export de texture 8K."""
import json
import numpy as np
from banc import OUT, save, digest
from scene import model
from engine import SceneIndex, Canvas
from opencl import Device
from verifier import guards
from metrics import timed, ram

def main():
    report=json.loads((OUT/'oracles.json').read_text())
    assert report['gt_4k']['panneaux']['rgb_differents']==0
    d=Device()
    guards(d)
    a,o,k,_=model()
    scene=SceneIndex(a,o,k)
    c,setup,_=timed(lambda:Canvas(scene,8192,8192,d))
    _,projection,_=timed(lambda:c.render('bande'))
    result=dict(resolution=[8192,8192],preparation_ms=setup,projection_ms=projection,
                noyau_gpu_ms=c.kernel_ms,transferts_ms=c.transfer_ms,vram_buffers_octets=d.bytes,
                memoire=ram(),texels_peints=int(np.count_nonzero(c.image!=c.base)),
                proteges_modifies=int(np.count_nonzero((c.image!=c.base)&(c.mask!=0))),
                hors_perimetre=int(np.count_nonzero((c.image!=c.base)&(c.owners()<0))),empreinte=digest(c.image))
    assert result['proteges_modifies']==result['hors_perimetre']==0
    save('sonde-8k.json',result)
    d.close()
if __name__=='__main__': main()

