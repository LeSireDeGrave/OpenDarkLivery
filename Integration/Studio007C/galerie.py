from pathlib import Path
import sys,json,hashlib,html
w=Path(sys.argv[1])
pages=['''<!doctype html><html lang="fr"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>ODL · Studio 3D 007C</title><style>
body{background:#121419;color:#f5f3ed;margin:4vw auto;max-width:1450px;padding:0 3vw;font:16px/1.5 system-ui}
small,a{color:#fac356}h1{font-size:clamp(32px,5vw,68px);line-height:1;margin:16px 0}h2{border-top:1px solid #49515d;padding-top:24px;margin-top:48px}
section{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(520px,100%),1fr));gap:20px}figure{margin:0}img{width:100%;display:block;background:#25282e;aspect-ratio:2/1;object-fit:contain}
figcaption{padding:10px 0;font-weight:600}a{margin-right:15px;text-underline-offset:4px}figure a{display:block;margin:0}p{color:#c3c6ce}strong{color:#fff}</style>
<small>OPEN DARK LIVERY　/　STUDIO 3D　/　CANDIDATE 007C</small>
<h1>Atelier et showroom</h1>
<p>Deux livrées sur des modèles locaux Assetto Corsa. Chaque image ouvre la capture originale. Les vues CSP utilisent le showroom studio_white. Les éclairages diffèrent de ceux de l’atelier.</p>
<a href="RAPPORT.md">Rapport</a><a href="verification.json">Contrôle des DDS</a><a href="banc2/mesures.json">Mesures des poignées et des UV</a>''']
def grid(items):
    pages.append('<section>')
    for path,title in items:
        assert (w/path).is_file(),path
        pages.append(f'<figure><a href="{path}"><img loading="lazy" src="{path}" alt="{title}"></a><figcaption>{title}</figcaption></figure>')
    pages.append('</section>')
for key,folder,name,file,skin,pose in [('zhonghua','Z27','27　Zhonghua · Vermillon et or','BODY_D.dds','Z27_BLANC','droite'),('formula','Formula','84　Formula K · Corail et marine','SkinBase.dds','FA84','dessus')]:
    pages.append(f'<h2>{name}</h2><p><a href="{folder}/{key}.odl">Projet natif</a><a href="{folder}/{file}">{file}</a><a href="{folder}/Vecta.svg">Logo SVG</a><a href="{folder}/mesures.json">Projections et protections</a></p>')
    grid([(folder+'/partage.png','ODL · Partagé'),(folder+'/ODL_007C_'+skin+'-'+pose+'.jpg','CSP · vue de contrôle'),(folder+'/studio.png','ODL · Showroom'),(folder+'/ODL_007C_'+skin+'-dos.jpg','CSP · trois-quarts')])
    grid([('etudes/'+key+str(j)+'.png','Étude '+('A' if j==1 else 'B')+(' · retenue' if (j==1)==(key=='formula') else '')) for j in (1,3)])
pages.append('<h2>Turquoise · même diffuse</h2><p>La sixième plage est encodée en RVB 0, 205, 166. Dans CSP, seule la carte de détail change entre les deux contrôles.</p>')
grid([('mire/historique.png','ODL · teinte héritée'),('mire/corrige.png','ODL · teinte neutralisée'),('mire/ODL_007C_MIRE-droite.jpg','CSP · AUTOMATIONRED'),('mire/ODL_007C_MIRE_BLANC-droite.jpg','CSP · Zhonghua_White')])
pages.append('<h2>Catalogue et atelier</h2>')
grid([('banc2/catalogue-Zhonghua.png','Catalogue · Zhonghua'),('banc2/catalogue-Formula K.png','Catalogue · Formula K'),('banc2/peugeot-306.png','Peugeot 306 Maxi · 2D'),('banc2/formula-projection.png','Formula K · poignées')])
if (w/'DPI/mesures.json').exists():
    pages.append('<h2>Dimensions et DPI simulés</h2>')
    grid([('DPI/'+f.name,f.stem) for f in sorted((w/'DPI').glob('ecran-*.png'))])
(w/'Galerie.html').write_text(''.join(pages)+'</html>',encoding='utf8')
