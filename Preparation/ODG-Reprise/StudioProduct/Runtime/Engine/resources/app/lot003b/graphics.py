import base64, os, struct, subprocess, tempfile
from pathlib import Path
import numpy as np
from engine import png

BIN=Path(__file__).resolve().parents[1]/'python'

def decode(asset,resolution):
    raw=base64.b64decode(asset['bytes'])
    ext=asset['ext']
    if ext=='svg':
        # Re-rasteriser les courbes et le texte à la qualité de travail.
        raw=subprocess.run([BIN/'rsvg-convert.exe','--keep-aspect-ratio','-w',str(resolution),'-h',str(resolution)],
                           input=raw,stdout=subprocess.PIPE,check=True).stdout
    elif ext in ('jpg','jpeg'):
        ppm=subprocess.run([BIN/'djpeg.exe','-rgb','-pnm'],input=raw,stdout=subprocess.PIPE,check=True).stdout
        header,dimensions,maximum,data=ppm.split(b'\n',3)
        w,h=map(int,dimensions.split())
        if header!=b'P6' or maximum!=b'255':raise ValueError('JPEG incompatible')
        rgb=np.frombuffer(data,np.uint8).reshape(h,w,3)
        return np.dstack((rgb,np.full((h,w),255,np.uint8)))
    elif ext=='webp':
        with tempfile.NamedTemporaryFile(suffix='.webp',delete=False) as f:
            f.write(raw)
        try:
            raw=subprocess.run([BIN/'dwebp.exe',f.name,'-quiet','-o','-'],capture_output=True,check=True).stdout
        finally:os.unlink(f.name)
    elif ext!='png':raise ValueError('Format graphique inconnu')
    if raw[:8]!=b'\x89PNG\r\n\x1a\n':raise ValueError('PNG attendu')
    w,h=struct.unpack_from('>II',raw,16)
    with tempfile.NamedTemporaryFile(suffix='.png',delete=False) as f:f.write(raw)
    try:
        pixels=np.empty((h,w),np.uint32)
        png(Path(f.name),pixels,False)
        return pixels.view(np.uint8).reshape(h,w,4)[::-1].copy()
    finally:os.unlink(f.name)

def sample(img,u,v):
    # Interpolation prémultipliée pour préserver les bords transparents.
    h,w=img.shape[:2]
    x=np.clip(u*w-.5,0,w-1);y=np.clip((1-v)*h-.5,0,h-1)
    i=x.astype(int);j=y.astype(int)
    dx=x-i;dy=y-j
    out=np.zeros((len(x),4),np.float32)
    for ox,oy,factor in [(0,0,(1-dx)*(1-dy)),(1,0,dx*(1-dy)),(0,1,(1-dx)*dy),(1,1,dx*dy)]:
        c=img[np.minimum(j+oy,h-1),np.minimum(i+ox,w-1)].astype(np.float32)/255
        c[:,:3]*=c[:,3,None]
        out+=c*factor[:,None]
    return out

