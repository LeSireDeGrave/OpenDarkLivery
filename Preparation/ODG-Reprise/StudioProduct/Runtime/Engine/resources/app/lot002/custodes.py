"""Essai documentaire LMU. Blender lit les captures et les images de qualification."""
import json,sys
from pathlib import Path
import bpy
import numpy as np
HERE=Path(__file__).resolve().parent
sys.path.insert(0,str(HERE.parent))
import preparer
OUT=HERE/'preuves'
preparer.ASSETS=OUT
SOURCE=preparer.LMU
ASSETS=HERE.parent/'assets'

def load(path):
    im=bpy.data.images.load(str(path))
    im.colorspace_settings.name='Non-Color'
    w,h=im.size
    buf=np.empty(w*h*4,np.float32)
    im.pixels.foreach_get(buf)
    bpy.data.images.remove(im)
    return np.rint(buf.reshape(h,w,4)[::-1]*255).astype(np.uint8)

def main():
    profile=json.loads((ASSETS/'Profil.json').read_text(encoding='utf-8-sig'))
    measures=[]
    protected=load(ASSETS/'Protection.png')[:,:,0]
    region=load(ASSETS/'Regions.png')
    wire=load(ASSETS/'Filaire.png')
    mire=preparer.tga(SOURCE/'Mire-UV.tga')
    for zone in profile['zones_de_garde']:
        if not zone['nom'].startswith('Custode'):
            continue
        p=np.array(zone['polygone_px'])
        x0,y0=p.min(0)
        x1,y1=p.max(0)
        y,x=np.ogrid[y0+.5:y1,x0+.5:x1]
        inside=np.zeros((y1-y0,x1-x0),bool)
        for (ax,ay),(bx,by) in zip(p,np.roll(p,1,axis=0)):
            if by!=ay:
                inside^=((ay>y)!=(by>y)) & (x<ax+(y-ay)*(bx-ax)/(by-ay))
        free=inside&(protected[y0:y1,x0:x1]==0)
        tile=mire[y0:y1,x0:x1,:3].copy()
        guide=wire[y0:y1,x0:x1]
        ink=(guide[:,:,3]>0)&(guide[:,:,:3]!=0).any(2)
        tile[ink]=guide[:,:,:3][ink]
        tile[~inside]//=3
        name=zone['nom'].split()[1]
        # Coupe commune aux colonnes 12/13, lisible sur les deux captures.
        contours=np.where((wire[y0:y1,3072,:3]==[0,255,0]).all(1))[0]+y0
        assert len(contours)==4
        preparer.png('custode-'+name+'.png',tile)
        measures.append(dict(cote=name,bornes_atlas=[int(k) for k in (x0,y0,x1,y1)],libres=int(free.sum()),
                             filaire_dans_garde=int((ink&inside).sum()),coupe_x=3072,
                             contours_verts_y=contours.tolist(),intervalles_texels=np.diff(contours).tolist(),
                             base_libre=int((free&(region[y0:y1,x0:x1,:3]==0).all(2)).sum())))
    views=[]
    for fname in ['09-gauche-detail.png','08-droite.png']:
        photo=load(SOURCE/'Showroom-mire'/fname)
        if fname.startswith('09'):
            crop=photo[530:865,1780:2320,:3]
        else:
            crop=photo[510:840,1080:1630,:3]
        preparer.png('detail-'+fname,crop)
        views.append(photo[::4,::4,:3])
    preparer.png('showroom-custodes.png',np.concatenate(views,axis=0))
    assert [z['libres'] for z in measures]==[85921,79245]
    (OUT/'custodes.json').write_text(json.dumps(dict(gardes=measures,releve=profile['surfaces']['raccords'],
        pas_case_texels=256,delta_centre_rangee_montant_retour={'gauche':256,'droite':-256},
        ecart_point_a_point_texels=None,ecart_metres=None),indent=2,ensure_ascii=False),encoding='utf-8')

main()

