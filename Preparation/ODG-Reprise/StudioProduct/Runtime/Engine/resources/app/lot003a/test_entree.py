"""Essai de bout en bout via PowerShell, PNG d'entrée RGBA et masque semi-transparent."""
import json
import subprocess
import tempfile
from pathlib import Path
import numpy as np
from banc import HERE,OUT,save
from engine import png

def main():
    with tempfile.TemporaryDirectory(dir=OUT) as work:
        loc=Path(work)
        mask=np.zeros((321,193),np.uint32)
        mask[:20]=0x01000000
        base=np.arange(mask.size,dtype=np.uint32).reshape(mask.shape)*1357
        png(loc/'mask.png',mask,True)
        png(loc/'base.png',base,True)
        subprocess.run(['powershell','-NoProfile','-File',str(HERE/'Lancer.ps1'),'--modele','panneaux',
                        '--taille','193x321','--pose','0.03','-0.02','0.12','1.08','--aa','2',
                        '--masque-alpha',str(loc/'mask.png'),'--texture',str(loc/'base.png'),
                        '--sortie',str(loc/'out.png'),'--backend','cpu'],check=True)
        pixels=np.empty_like(mask)
        png(loc/'out.png',pixels,False)
        assert np.array_equal(base[mask!=0],pixels[mask!=0]) and np.array_equal(base>>24,pixels>>24)
        assert np.count_nonzero(base!=pixels)>0
        result=json.loads((loc/'out.json').read_text())
        result.update(dimensions=[193,321],alpha_conserve=True,masque_alpha_un_preserve=True)
        save('entree-cli.json',result)
if __name__=='__main__':main()

