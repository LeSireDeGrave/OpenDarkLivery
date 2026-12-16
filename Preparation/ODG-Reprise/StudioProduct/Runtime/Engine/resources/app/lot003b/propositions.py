import json,subprocess
from studio import HERE,model,fresh,Studio
from projectors import projector
from graphics import BIN
from document import layer
import numpy as np
OUT=HERE/'preuves'
PROJECTS=HERE/'projets'

def svg(w,h,body):
    return f'<svg xmlns="http://www.w3.org/2000/svg" width="{w}" height="{h}" viewBox="0 0 {w} {h}">{body}</svg>'.encode()
SPORT=svg(1200,330,'''
<defs><linearGradient id="a"><stop stop-color="#1289fa"/><stop offset="1" stop-color="#0036af"/></linearGradient>
<pattern id="b" width="17" height="20" patternUnits="userSpaceOnUse"><path d="M0 20L14 0" stroke="#092b46" stroke-width="5"/></pattern></defs>
<path fill="url(#a)" d="M0 280L250 215 613 32 1160 10 1190 82 690 150 395 294 0 328Z"/>
<path fill="#96ff53" d="M0 304L398 260 734 90 1160 63 1200 89 773 119 430 285 0 318Z"/>
<path fill="url(#b)" d="M620 40L1070 15 1000 63 565 103Z"/>
<path fill="#ff543a" d="M940 114l180-22-12 15-200 28Z"/>''')
TOP=svg(460,1050,'''
<path fill="#0756d5" d="M10 1050V770L219 393 285 0H411L302 484 84 894 65 1050Z"/>
<path fill="#96ff53" d="M94 1050L113 846 306 479 414 0H438L331 492 135 868 120 1050Z"/>
<path fill="#ff573d" d="M147 920L157 836 238 687 209 781Z"/>''')
PREMIUM=svg(1200,330,'''
<defs><linearGradient id="c" x2="0" y2="1"><stop stop-color="#872b47"/><stop offset="1" stop-color="#321827"/></linearGradient></defs>
<path fill="url(#c)" d="M0 40Q210 -15 485 125T900 166Q1060 117 1200 30V330H0Z"/>
<path fill="none" stroke="#e0b872" stroke-width="5" d="M0 42Q210 -13 485 127T900 168Q1060 119 1200 32"/>
<path stroke="#b48b50" stroke-width="2" fill="none" d="M0 53Q210 -2 485 138T900 179Q1060 130 1200 43"/>
<text x="822" y="261" fill="#eedab5" font-family="serif" font-size="33" letter-spacing="8">AUREL</text>''')
SPINE=svg(430,1050,'''
<path fill="#4a1930" d="M155 0H275Q254 330 262 560L287 1050H144L166 560Q173 330 155 0Z"/>
<path fill="none" stroke="#bf934b" stroke-width="4" d="M146 0Q162 340 157 560L134 1050M284 0Q263 340 271 560L297 1050"/>''')

def badge(premium):
    if premium:
        return svg(180,180,'<circle cx="90" cy="90" r="85" fill="#eadaae" stroke="#b69254" stroke-width="5"/><circle cx="90" cy="90" r="74" fill="none" stroke="#512235" stroke-width="2"/><text x="90" y="126" text-anchor="middle" fill="#492036" font-family="serif" font-size="105">28</text>')
    return svg(220,140,'<path fill="#eaffeb" d="M26 4H218L194 136H2Z"/><path fill="#fe583b" d="M26 4H218L216 14H24Z"/><text x="109" y="113" text-anchor="middle" fill="#102535" font-weight="bold" font-style="italic" font-family="sans-serif" font-size="119">71</text>')

def make(name,premium,n=1024):
    data=model()
    a,_,seed,sha=data
    d=fresh(a,sha,n)
    d.state['base']=[226,213,181,255] if premium else [18,37,54,255]
    seeds=np.unique(a.parts,return_index=True)[1].tolist()
    def put(raw,view,pose,label,ext='svg'):
        l=layer(d.asset(ext,raw),projector(view),seed);l.update(pose=pose,scope=seeds,name=label)
        d.state['layers'].append(l)
        return l
    put(SPINE if premium else TOP,'dessus',[0,0,2.1,4.9,0],'Colonne dorsale' if premium else 'Éclair dorsal')
    side=put(PREMIUM if premium else SPORT,'gauche',[0,-.12,4.8,1.15,0],'Flanc maître')
    clone=d.duplicate(side['id'],True)
    # Sens de lecture du parcours longitudinal, à conserver pour les décors abstraits.
    if not premium:d.change(clone,mirror=[True,False])
    plaque=badge(premium)
    door=put(plaque,'gauche',[.60,.045,.36,.36 if premium else .23,0],'Écusson équipe, derrière la plaque native')
    d.duplicate(door['id'],True)
    # PNG transparent réellement importé, avec son dessin vectoriel conservé.
    mark=svg(240,110,'<path fill="#d5aa60" d="M8 92L76 9 142 92H117L76 42 39 92Z"/><path fill="#f3e5be" d="M106 12h26l28 34 29-34h35l-64 78Z"/>' if premium else '<path fill="#e6ffec" d="M10 95L84 12H124L52 95ZM73 95L147 12H188L114 95Z"/><path fill="#ff563b" d="M138 95L203 23H238L176 95Z"/>')
    d.asset('svg',mark)
    decal=subprocess.run([BIN/'rsvg-convert.exe'],input=mark,stdout=subprocess.PIPE,check=True).stdout
    put(decal,'dessus',[.45 if not premium else 0,-1.45,.47,.22,0],'Emblème de capot','png')
    put(mark,'arriere',[0,.12,.58,.27,0],'Signature arrière')
    d.state['proposal']=name
    d.save(PROJECTS/(name+'.odl3b'))
    s=Studio(d,data);s.export(OUT/(name+'.png'));s.close()
    return d

if __name__=='__main__':
    OUT.mkdir(exist_ok=True);PROJECTS.mkdir(exist_ok=True)
    make('Sprint-71',False);make('Aurel-28',True)

