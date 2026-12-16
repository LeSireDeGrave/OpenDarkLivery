"""Recompose la section chiffrée du rapport à partir des JSON déjà qualifiés."""
import json
from pathlib import Path
from statistics import median
import ctypes as C
import msvcrt
from banc import HERE,OUT,SIZES


def read(name): return json.loads((OUT/name).read_text(encoding='utf-8'))
def fr(x,n=1): return f'{x:,.{n}f}'.replace(',',' ').replace('.',',')
def duo(s,n=1): return fr(s['mediane'],n)+' / '+fr(s['p95'],n)


def storage():
    class Standard(C.Structure):
        _fields_=[('allocation',C.c_int64),('logical',C.c_int64),('links',C.c_uint32),
                  ('delete_pending',C.c_uint8),('directory',C.c_uint8)]
    info=C.WinDLL('kernel32',use_last_error=True).GetFileInformationByHandleEx
    info.argtypes=[C.c_void_p,C.c_int,C.c_void_p,C.c_uint32]
    target=OUT/'disque.json'
    def usage(path):
        files=size=allocation=0
        for p in path.rglob('*'):
            if p==target or not p.is_file(): continue
            data=Standard()
            with p.open('rb') as f:
                if not info(msvcrt.get_osfhandle(f.fileno()),1,C.byref(data),C.sizeof(data)):
                    raise C.WinError(C.get_last_error())
            files+=1;size+=data.logical;allocation+=data.allocation
        return dict(fichiers=files,octets_logiques=size,octets_alloues=allocation)
    target.write_text(json.dumps(dict(version=1,exclusion='Ce relevé et les structures des répertoires',
                                      lot003a=usage(HERE),laboratoire=usage(HERE.parent)),indent=2,ensure_ascii=False),encoding='utf-8')


def main():
    report=HERE/'RAPPORT.md'
    static=report.read_text(encoding='utf-8')
    begin='<!-- mesures-debut -->'
    end='<!-- mesures-fin -->'
    if begin in static: static=static[:static.index(begin)]+static[static.index(end)+len(end):].lstrip('\n')
    section=['## Résultats des passages livrés','',
             'Poste Windows, Ryzen 7 7800X3D, huit threads OpenMP, RTX 5070 de 12 Gio. Chaque couple a reçu un échauffement, puis cinq passages mesurés. Les cellules de temps donnent **médiane / p95 en millisecondes**. Le p95 est le percentile interpolé des cinq observations. La pose déplacée combine translation, rotation de 0,12 radian et échelle de 1,08. Les JSON contiennent chaque observation et chaque motif.','',
             '| GT et backend | Préparer le cache | Première peinture | Modifier la bande | Reconstruire depuis le GLB en HQ |',
             '|---|---:|---:|---:|---:|']
    cold=read('reconstructions-integrales.json')
    for w,h in SIZES:
        name=f'gt-{w}x{h}'
        data=read(name+'.json')['resultats']
        for k,r in data.items():
            section.append(f"| [{w} × {h}](preuves/{name}.json) {k.upper()} | {duo(r['preparation_ms'])} | {duo(r['premiere_projection_ms'],2)} | {duo(r['motifs']['bande']['modification_ms'],2)} | {duo(cold[name][k]['depuis_source_HQ_ms'],0)} |")
    section+=['','La préparation commence avec les index spatiaux disponibles. La première peinture effectue le motif large à un échantillon et renvoie le RGBA en mémoire hôte. La dernière colonne recharge réellement le GLB, reconstruit le graphe, les index et la visibilité, projette à quatre échantillons et rapatrie l’image. Le processus et le contexte OpenCL sont chauds. Le PNG et la présentation écran sont chronométrés séparément. [Décomposition des reconstructions](preuves/reconstructions-integrales.json)','',
              '| GT | Texels peints par le motif large | Couleurs différentes / comparables | Écart maximal des centres, mm | Buffers OpenCL, Mio | RAM résidente du banc GPU, Mio |',
              '|---|---:|---:|---:|---:|---:|']
    for w,h in SIZES:
        r=read(f'gt-{w}x{h}.json')['resultats']['gpu']
        m=r['motifs']['panneaux'];p=m['precision']
        section.append(f"| {w} × {h} | {fr(m['texels_peints'],0)} | {p['differents']} / {p['comparables']} | {fr(p['max_m']*1000,3)} | {fr(r['vram_buffers_octets']/2**20,1)} | {fr(r['memoire']['resident_octets']/2**20,1)} |")
    section+=['','Les six motifs et les poses modifiées ont produit des empreintes RGBA identiques sur CPU et GPU pour les dix couples modèle–résolution. La carte des propriétaires concorde également. Les masques, la géométrie source et les PNG relus satisfont les contrôles du banc. Sur le motif large GT 4K, une exécution indépendante du Python/NumPy 002 retrouve chaque couleur et chaque propriétaire peint. [Oracles indépendants](preuves/oracles.json)','',
              'Les deux panneaux ont reçu les mêmes poses, résolutions et tests CPU/GPU. Leur paire est acceptée explicitement et un troisième triangle occulte une partie de la surface. '+ ' · '.join(f'[{w} × {h}](preuves/panneaux-{w}x{h}.json)' for w,h in SIZES),'']
    d=read('diagnostic.json');p=d['reference'];q=d['comparatif_preparation_2k_ms']
    section+=['### Coûts et choix d’optimisation','',
              f"Le NumPy 002 projette le motif large en {fr(p['non_instrumente_ms']/1000,2)} s à 512². Le traçage par ligne porte le passage à {fr(p['somme_instrumentee_ms']/1000,2)} s. Le tableau répartit exclusivement ce passage instrumenté. Les fonctions appelées sont facturées à leur site d’appel. Le graphe d’adjacence d’origine demande {duo(p['graphe_002_ms'])} ms.",'',
              '| Phase instrumentée de la référence | Temps, ms |','|---|---:|']
    names={'preparation':'Préparation','texels_exclus':'Texels exclus','index_occultants':'Index des occultants','allocations_copies':'Allocations et copies du fond',
           'parcours_faces':'Parcours des faces','texels_et_barycentriques_uv':'Centres de texels et poids UV','interpolation_monde':'Interpolation monde',
           'motif':'Échantillonnage du motif','recherche_triangles':'Recherche des triangles candidats','occultation':'Tests de visibilité et boucle des candidats',
           'barycentriques_occultation':'Poids barycentriques pour la profondeur','ecriture_texture':'Écriture RGB et propriétaire'}
    for phase,ms in p['profil_instrumente_ms'].items():section.append(f'| {names[phase]} | {fr(ms,2)} |')
    four=read('gt-4096x4096.json')['resultats']
    section+=['',
              f"À 2K sur un thread, passer d’une grille 32² à 128² ramène la préparation des propriétaires de {fr(q['grille32_threads1']['mediane'])} à {fr(q['grille128_threads1']['mediane'])} ms. La même grille 128² avec huit threads prend {fr(q['grille128_threads8']['mediane'])} ms. La grille affine suffit pour la direction fixe qualifiée. Une rotation du projecteur demanderait un nouvel index de profondeur. Le BVH généraliste reste une option pour ce futur cas.",
              '', '| Bande GT 4K sur cache prêt | Tuiles modifiées, ms | Toutes les tuiles, ms | Noyau GPU seul, ms | Transferts, ms |','|---|---:|---:|---:|---:|']
    for key,r in four.items():
        m=r['motifs']['bande']
        section.append(f"| {key.upper()} | {duo(m['modification_ms'],2)} | {duo(m['projection_sans_tuiles_sales_ms'],2)} | {duo(m['noyau_gpu_ms'],2) if key=='gpu' else 's.o.'} | {duo(m['transferts_ms'],2) if key=='gpu' else 's.o.'} |")
    aa=d['aa_vs_oracle_16']
    section+=['',f"Contre l’oracle à seize échantillons, l’erreur absolue moyenne RGB passe de {fr(aa['1']['erreur_absolue_moyenne_rgb'],3)} à {fr(aa['4']['erreur_absolue_moyenne_rgb'],3)} niveau par canal avec quatre échantillons. Ce bénéfice motive les deux niveaux aperçu et validation. [Essais comparatifs](preuves/diagnostic.json)",'']
    ui=read('interaction.json')
    section+=['### Objectifs interactifs et 8K','',
              f"L’aperçu 512² atteint **{fr(ui['fps'])} images/s** sur 48 images mesurées après quatre images de chauffe. Le délai entre la modification logicielle et le retour de l’échange des buffers vaut **{duo(ui['entree_logicielle_vers_swap_ms'],2)} ms**. Le dessin et le swap représentent {duo(ui['dessin_swap_ms'],2)} ms. La validation HQ 4K sur cache prêt, y compris image Blender et vue redessinée, prend {fr(ui['validation_HQ_4k_ms'])} ms sur le passage capturé. Ces mesures qualifient les objectifs de 30 images/s et 50 ms pour la trajectoire, la fenêtre et la machine essayées. La latence physique souris–écran reste non mesurée. [Interaction](preuves/interaction.json)",'']
    if (OUT/'sonde-8k.json').exists():
        eight=read('sonde-8k.json')
        section+= [f"Après la qualification 4K, la sonde 8K a projeté une bande en mémoire. Elle a réservé {fr(eight['vram_buffers_octets']/2**20)} Mio de buffers OpenCL, préparé le cache en {fr(eight['preparation_ms'])} ms et renvoyé la projection en {fr(eight['projection_ms'])} ms. Le banc n’a écrit aucune texture 8K sur disque. Un seul passage a été réalisé. **8K exploratoire**, sans verdict de production. [Mesure](preuves/sonde-8k.json)",'']
    if 'operateur_modal' in ui:
        gestures=', '.join(f"{r['geste']} {fr(r['evenement_vers_dessin_ms'])} ms" for r in ui['operateur_modal'])
        section+= [f"Trois événements injectés dans la fenêtre ont également traversé le véritable opérateur modal. Du dépôt de l’événement au rappel de dessin de la vue, les délais mesurés sont {gestures}. Le relâchement a validé chaque pose en haute qualité.",'']
    if (OUT/'interaction-sous-charge.json').exists():
        loaded=read('interaction-sous-charge.json')
        section+= [f"Un second contexte de mesure, avec une reconstruction du banc autonome en parallèle, a donné {fr(loaded['fps'])} images/s et {fr(loaded['entree_logicielle_vers_swap_ms']['p95'])} ms au p95. [Passage sous charge](preuves/interaction-sous-charge.json)",'']
    if (OUT/'filtrage.json').exists():
        filters=read('filtrage.json')
        f=filters['512']['1']
        section+= [f"Sur les {f['abscisses']} abscisses exploitables de la GT à 512² au premier mip, le filtrage bilinéaire après réduction 2 × 2 présente un écart moyen de {fr(f['erreur_rgb_moyenne_lineaire'],2)} niveaux RGB entre lèvres. Renormaliser les poids sur l’îlot visible de chaque lèvre donne {fr(f['erreur_rgb_moyenne_renormalisee_meme_ilot'],2)} niveaux. Cette sonde lit l’atlas sans le modifier. La dilatation synthétique à un texel remplit deux positions autorisées et préserve le texel protégé et la position à deux donneurs. [Filtrage et marges](preuves/filtrage.json)",'']
    cold4=cold['gt-4096x4096']['gpu']['depuis_source_HQ_ms']
    section+= [f"**Objectif de projection intégrale 4K en deux secondes** — {'GO' if cold4['p95']<2000 else 'NO-GO au p95'} sur cette GT et ce poste. La reconstruction HQ depuis le GLB prend {duo(cold4,0)} ms, image RGBA disponible en mémoire hôte.",'']
    pos=static.index('## Reproduction')
    report.write_text(static[:pos]+begin+'\n'+'\n'.join(section)+'\n'+end+'\n\n'+static[pos:],encoding='utf-8')
    storage()

if __name__=='__main__':main()

