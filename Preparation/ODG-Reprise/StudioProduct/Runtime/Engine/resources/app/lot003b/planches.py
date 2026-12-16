"""Planches à partir des captures Blender, cadrage identique pour les deux propositions."""
import struct,subprocess
import numpy as np
from propositions import OUT,BIN,svg
from engine import png

def rows(name):
    views=['trois_quarts','gauche','droit','avant','dessus','arriere']
    labels=['Trois-quarts','Flanc gauche','Flanc droit','Avant','Dessus','Arrière']
    board=np.full((1210,1620),0xff27242a,np.uint32)
    for i,view in enumerate(views):
        path=OUT/f'{name}-{view}.png'
        w,h=struct.unpack_from('>II',path.read_bytes(),16)
        snap=np.empty((h,w),np.uint32);png(path,snap,False)
        x=i%3*540;y=i//3*605
        crop=snap[::-1][int(h*.50)-280:int(h*.50)+280,int(w*.617)-265:int(w*.617)+265]
        board[y:y+560,x:x+530]=crop
        caption=svg(530,36,f'<rect width="530" height="36" fill="#2a2427"/><text x="12" y="25" font-family="sans-serif" font-size="18" fill="#f3ede6">{name} · {labels[i]}</text>')
        tmp=OUT/'etiquette-planche.png'
        subprocess.run([BIN/'rsvg-convert.exe','-o',tmp],input=caption,check=True)
        text=np.empty((36,530),np.uint32);png(tmp,text,False)
        board[y+560:y+596,x:x+530]=text[::-1]
        tmp.unlink()
    png(OUT/f'{name}-planche.png',board[::-1].copy(),True)
if __name__=='__main__':
    for name in ('Sprint-71','Aurel-28'):rows(name)

