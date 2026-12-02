# ODL-AUTOMESH-007

## Acquisition adaptative

Dans **Reconstruire le véhicule en 3D**, **Mesurer et proposer les prochaines vues** traite les captures d’ajustement, produit une carte consultable dans le Studio et garde l’assistant ouvert. Il propose des orientations générales et des vues rapprochées avec distance et région visée. Indiquer **Vue rapprochée** à l’import indique au moteur quelles silhouettes sont partielles. Les pixels hors champ et les régions situées derrière ce plan de prise de vue restent disponibles pour les autres caméras.

Le classement croise le défaut de couverture du support fixe, la visibilité, la parallaxe et les cellules UV décodées par une seule direction. Leur position provisoire est déterminée par intersection avec le support et sert à planifier la prise de vue. Les observations déjà triangulées restent les ancrages lorsque les captures et caméras précédentes et leur repère sont inchangés. Si cette condition cesse d’être remplie, le moteur recalcule la triangulation. Chaque tour conserve son rapport et ses observations.

Le mode 007 assemble les surfaces UV effectivement mesurées, les surfaces appuyées par les profondeurs disponibles et le complément de l’enveloppe. Les méthodes 005, Poisson, Delaunay, transfert direct et panneaux 006 restent accessibles. Ball Pivoting peut être choisi avec un Python Open3D local configuré par `ODL_AUTOMESH_OPEN3D_PYTHON`. Le parcours panneaux, la planification et la fusion de cartes existantes fonctionnent sur CPU. La production de cartes via COLMAP PatchMatch utilise l’accélérateur de cette distribution. [Commandes COLMAP](https://colmap.github.io/cli.html) · [Reconstruction de surfaces Open3D](https://www.open3d.org/docs/release/tutorial/geometry/surface_reconstruction.html)

Les catégories capot, toit, portière et aile guident la recherche de couverture UV indépendamment du véhicule. Les indications de pièces et de matériaux restent estimées. SAM 2 produit des masques guidés par des invites. Son intérêt pour attribuer des noms de pièces ou des familles de matériaux sur ces références reste à mesurer. [Publication SAM 2](https://proceedings.iclr.cc/paper_files/paper/2025/file/45c1f6a8cbf2da59ebf2c802b4f742cd-Paper-Conference.pdf)

## Filaire raster

Importer un PNG statique ou sélectionner le calque du filaire d’un PSD ou XCF. L’import conserve les dimensions de l’atlas, les décalages de calque et la transparence. Le choix de polarité et du contraste agit uniquement sur la lecture des traits. L’assistant affine les traits, repère les intersections et les extrémités, puis triangule les faces closes avec leurs arêtes en contraintes. Il exporte le SVG et un GLB à plat doté des UV de l’atlas. [Amincissement de Zhang et Suen](https://doi.org/10.1145/357994.358023)

Le mode **007 · Filaire raster déformé** calcule les positions 3D locales des faces complètes à partir d’ancrages UV/3D voisins d’un même îlot. Les contraintes rejettent notamment les recouvrements avec le maillage mesuré et les ancrages trop dispersés. Les faces sans support suffisant restent disponibles à plat. Les positions déduites s’exportent avec `PanelInterpolation` et `odlInterpolatedUvSet`. Les observations originales portent leur provenance mesurée.

## Qualification sur les véhicules autorisés

Executive Sedan, Boxy Off-Roader et GT Race Car sont les mêmes actifs indépendants de Vinish sous CC BY 4.0 que pour 005 et 006. Chaque recette démarre avec les 25 poses de réglage historiques et garde les quatre vues de contrôle indépendantes. Deux tours de recette ajoutent des poses générales et rapprochées. Ce budget sert à reproduire la qualification. L’assistant permet une acquisition ouverte. Les originales ont servi au rendu des captures et du filaire UV, ainsi qu’à la mesure. La reconstruction 3D reçoit les images, les caméras et les dimensions de la recette. [Véhicules de référence](https://vinish.dev/free-3d-models/realistic-cars) · [Modèles de compétition](https://vinish.dev/free-3d-models/racing)

| Référence | Points triangulés avant → après | Surfaces peinturables couvertes à 10 mm par des faces UV · 005 → 007 | Cellules UV visibles en contrôle · 005 / 006 / 007 | IoU des silhouettes · 005 / 006 / 007 |
|---|---:|---:|---:|---:|
| Executive Sedan | 27 047 → 27 536 | 98,79 → 98,92 % | 43 020 / 43 253 / 43 188 | 99,00 / 93,65 / 99,01 % |
| Boxy Off-Roader | 20 993 → 21 283 | 94,64 → 94,93 % | 23 259 / 25 458 / 23 693 | 97,67 / 84,94 / 97,70 % |
| GT Race Car | 30 433 → 30 584 | 99,05 → 99,24 % | 56 954 / 56 115 / 57 240 | 98,66 / 83,22 / 98,63 % |

La mesure de couverture est pondérée par l’aire originale. Les rapports donnent aussi les seuils de 25 et 50 mm, la géométrie visible sans UV de peinture, les surfaces occultées accessibles depuis d’autres points de vue et les surfaces encloses selon les directions sondées. Cette dernière mesure dépend de la géométrie et du sondage extérieur. La production mesure ses gains sur un support fixe, tandis que la recette compare le résultat à une référence indépendante. La texture finale conserve la géométrie du maillage avant texturation.

Les captures couvraient déjà pratiquement tout l’extérieur peinturable. Après les deux tours, la couverture à 10 mm progresse de 0,13 à 0,29 point sur cette classe. La reprojection RMS sur les vues indépendantes reste entre 0,375 et 0,586 px. Les gains sont modestes. La GT perd 0,22 point de couverture globale à 25 mm et ses bords ouverts passent de 261 à 263 m. Le 4×4 et la berline raccourcissent leurs bords ouverts d’environ 5 m et 6 m. Les trois résultats 007 ont zéro arête non-manifold.

Le rapport par étape sépare la part optiquement exposée, les codes non décodés, les cellules observées dans plusieurs vues, les pertes de triangulation, la couverture des nuages, le maillage UV et volumétrique, la fusion et le GLB texturé. Les groupes d’échec distinguent notamment les ambiguïtés, les rayons uniques, le manque de parallaxe et l’incohérence de reprojection. Par exemple, sur l’extérieur peinturable du 4×4, 14,017 m² sont optiquement exposés après ajout des vues, 13,814 m² sont décodés et 13,296 m² correspondent à des cellules triangulées. La précision des nuages triangulés 007 au 95e centile est comprise entre 1,04 et 1,85 mm, et celle des nuages denses historiques entre 7,87 et 8,54 mm.

| Extérieur peinturable à 10 mm | Nuage triangulé 007 | Nuage COLMAP | Poisson avant fusion | Maillage UV 007 | Fusion 007 et GLB texturé |
|---|---:|---:|---:|---:|---:|
| Executive Sedan | 57,75 % | 85,10 % | 92,74 % | 98,92 % | 99,58 % |
| Boxy Off-Roader | 42,59 % | 68,45 % | 72,99 % | 94,93 % | 96,52 % |
| GT Race Car | 70,61 % | 81,68 % | 90,77 % | 99,24 % | 99,55 % |

La distance au nuage dépend de l’espacement des points. Sur le 4×4, le nuage UV atteint déjà 99,11 % à 25 mm. Le passage au maillage rapproche la surface entre les points et ne crée pas de mesure supplémentaire à ces emplacements.

Le script `automesh_surface_tools.py depth-filter` rapproche les pixels avec profondeur valide des cartes photométriques et géométriques. La stéréo historique fournit environ 20,9 millions de pixels positifs par cas avant cohérence géométrique et entre 3,70 et 4,09 millions après. Ces totaux décrivent la stéréo sur toutes les images. La couverture des surfaces peinturables se mesure séparément. [Format des cartes COLMAP](https://colmap.github.io/format.html#depth-and-normal-maps)

Le filaire PNG de chaque atlas a été traité de bout en bout. Sur la berline, le 4×4 et la GT, le moteur détecte respectivement 15 401, 12 601 et 4 819 faces closes. Il peut placer 104, 602 et 26 faces raster complètes après contrôle. Les exports affichent séparément les résultats à plat et les estimations 3D.

## Studio et Model Finder

La sculpture glTF statique propose lissage, élévation et creusement. Elle suit les sommets connectés, protège les points UV mesurés et valide les normales et l’orientation des triangles. Le Studio conserve les atlas, les matériaux et leurs coordonnées UV. L’aperçu actualise la géométrie à la fin de chaque passe, puis l’ensemble est enregistré comme une modification annulable du projet. Le graphe PBR ajoute un micrograin procédural utilisable sur les cartes de matériau.

Model Finder dispose d’un mode explicite de recherche et d’import dans les copies hors connexion. La recette vérifie le repli GLB → archive glTF, l’import natif, le maintien de la licence et le refus d’une copie locale dont l’empreinte a changé. Elle utilise un transport de test. L’authentification et le téléchargement sur le compte réel restent à qualifier avec une configuration Sketchfab enregistrée. [OAuth Sketchfab](https://sketchfab.com/developers/oauth) · [API de téléchargement](https://sketchfab.com/developers/download-api/downloading-models)

Release Windows et outils dans `E:\OpenDarkLivery\Development\desktop-runtime\release-odl-automesh-007`. Détails des cas, captures, GLB et ODL dans `E:\OpenDarkLivery\Development\qualification\ODL-AUTOMESH-007\validation`. Linux et macOS restent à qualifier.
