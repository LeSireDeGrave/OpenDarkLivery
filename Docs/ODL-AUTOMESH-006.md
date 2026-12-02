# ODL-AUTOMESH-006

## Utilisation

Dans **Reconstruire le véhicule en 3D**, choisir Poisson avec réinsertion des panneaux mesurés, Delaunay avec réinsertion, Poisson avec transfert UV contrôlé, les panneaux UV sur CPU ou l’enveloppe AutoMesh-005. La référence 005 reste disponible pour les usages où les silhouettes complètes priment.

La fusion et le maillage peuvent s’exécuter sur CPU à partir des cartes de profondeur et de normales calibrées. ODL produit ces cartes avec COLMAP PatchMatch lorsque l’accélérateur est disponible. La reconstruction des panneaux fonctionne sur CPU directement à partir des captures de la mire et des caméras calibrées. Les exécutions n’exigent ni Blender ni un modèle automobile externe. Le comparateur Ball Pivoting utilise un environnement Python et Open3D facultatif. [Commandes COLMAP](https://colmap.github.io/cli.html) · [Reconstructions Open3D](https://www.open3d.org/docs/release/tutorial/geometry/surface_reconstruction.html)

Les observations UV produisent les pistes communes qui guident la fusion géométrique des profondeurs. Le nouveau maillage se construit à partir de cette fusion. Le transfert exploite les contrôles d’aire et d’orientation d’UV Match, la proximité dans l’espace, l’orientation des normales, l’appartenance à un même îlot et l’écart de l’interpolation. Les triangles transférés portent `odlTransferredUvSet` et les seules mesures portent `odlObservedUvSet`. Les preuves originales restent dans `observations-uv.ply`, `carrosserie-observee.glb` et `qualification.json`. [Pistes communes dans COLMAP](https://github.com/colmap/colmap/blob/4.2.1/src/colmap/mvs/model.cc)

La méthode inverse vectorise les contours des îlots mesurés dans `contours-uv.svg`. Elle triangule les lacunes locales à plat avec des bords ancrés sur les positions observées. Les lacunes de forme incertaine et les îlots non observés restent ouverts. Le filaire officiel et les textures de livraison sont inchangés. La vectorisation d’un filaire raster seul, avec des panneaux entiers non observés, reste hors du périmètre validé.

La carte `carte-acquisition.glb` affiche en rouge les régions qui manquent de mesures cohérentes. `acquisition.json` donne leur surface, la géométrie utilisée comme support et les angles proposés, classés selon la surface visible depuis la nouvelle pose. Les vues de contrôle restent exclues du calcul. Les régions sont des suggestions géométriques. La portée de la carte dépend des surfaces présentes dans sa géométrie de support.

## Qualification

Les trois références sont Executive Sedan, Boxy Off-Roader et GT Race Car, des modèles indépendants de Vinish sous CC BY 4.0. Les captures sont des rendus de ces actifs adaptés avec xatlas, avec quatre perspectives par cas réservées au contrôle. Les maillages originaux servent uniquement à mesurer les résultats. Le cas GT est également évalué avec ses poses estimées par COLMAP SIFT CPU et ses cartes de profondeur correspondantes. Les cartes des essais comparatifs proviennent de la qualification 005 effectuée avec PatchMatch CUDA. [Véhicules de référence](https://vinish.dev/free-3d-models/realistic-cars) · [Véhicules de compétition](https://vinish.dev/free-3d-models/racing) · [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)

La couverture est la part de la surface de référence à la distance indiquée du maillage. L’IoU est la moyenne des quatre vues indépendantes. Les mètres de bords sont calculés dans la géométrie, y compris les ouvertures et les bords non raccordés entre parties. Le détail par méthode, par vue et par occultation figure dans `comparaison-surfaces.json` et `comparaison-005.json`.

| Véhicule et caméras | Couverture 25 / 50 mm · 005 | Couverture 25 / 50 mm · Poisson + UV mesurés | IoU · 005 / Poisson + UV | Bords ouverts · 005 / Poisson + UV |
|---|---:|---:|---:|---:|
| Executive Sedan · connues | 28,88 / 40,46 % | 27,18 / 36,42 % | 99,0 / 93,6 % | 313 / 282 m |
| Boxy Off-Roader · connues | 30,94 / 46,99 % | 30,58 / 42,70 % | 97,7 / 84,9 % | 580 / 524 m |
| GT Race Car · connues | 46,96 / 55,89 % | 45,77 / 53,89 % | 98,7 / 83,2 % | 261 / 255 m |
| GT Race Car · estimées | 47,06 / 55,79 % | 46,32 / 53,85 % | 98,5 / 84,6 % | 264 / 235 m |

| Méthode indépendante | Sedan · 25 / 50 mm | Off-Roader · 25 / 50 mm | GT connue · 25 / 50 mm | GT estimée · 25 / 50 mm |
|---|---:|---:|---:|---:|
| Panneaux UV | 17,63 / 26,79 % | 14,70 / 25,88 % | 27,56 / 32,60 % | 27,57 / 32,57 % |
| Poisson | 26,44 / 35,86 % | 27,78 / 37,20 % | 43,89 / 52,26 % | 44,61 / 52,87 % |
| Delaunay | 24,74 / 33,67 % | 26,83 / 36,40 % | 45,63 / 51,54 % | 45,49 / 51,84 % |
| Delaunay + UV mesurés | 25,97 / 35,48 % | 28,88 / 41,65 % | 46,54 / 52,45 % | 46,17 / 52,40 % |
| Ball Pivoting | 24,43 / 33,51 % | 25,74 / 35,19 % | 42,61 / 49,54 % | 42,06 / 49,42 % |

Les points issus de la triangulation UV ont une erreur médiane de 0,74 à 1,39 mm. Les nuages issus de la fusion dense contiennent 120 290 à 188 125 points, avec une erreur médiane point vers référence de 1,47 à 1,97 mm et un 95e centile de 7,86 à 8,53 mm. L’écart important entre la précision du nuage et la couverture du maillage reflète les zones non mesurées ainsi que les effets du maillage. Les estimations de caméra de la GT portent l’erreur médiane des points UV de 0,74 à 0,85 mm.

Avec Poisson et réinsertion des mesures, l’erreur quadratique moyenne sur les décorations des vues indépendantes reste de 0,38 à 0,61 pixel. La visibilité des cellules fluctue avec les occultations du complément. Sur la GT connue, 56 115 cellules cumulées sont visibles avec Poisson et réinsertion, 57 476 avec Delaunay et réinsertion et 56 954 avec 005. Le transfert direct Poisson augmente l’erreur de projection des décorations et réduit la visibilité des UV dans les quatre cas. Ses cartes restent des UV transférés avec une provenance dédiée.

La fusion CPU a pris de 2,7 à 6,4 s, le maillage Poisson de 2,2 à 3,1 s, Delaunay de 4,4 à 11,9 s et Ball Pivoting de 2,2 à 3,4 s. Ces durées excluent la production des profondeurs. Les pics résidents observés pour les exécutables natifs étaient de 529–535 Mio pour la fusion, 279–358 Mio pour Poisson et 205–300 Mio pour Delaunay. Le comparateur Open3D rapporte directement la mémoire de l’interpréteur Python.

Poisson avec mesures est la variante 006 proposée en premier pour les surfaces autonomes. Elle a la meilleure couverture à 50 mm parmi les méthodes 006 testées et zéro arête non-manifold dans les quatre cas. L’enveloppe 005 conserve la meilleure couverture globale et les meilleures silhouettes. La revue des images Studio montre des volumes approximatifs autour des roues, du nez et des plans inférieurs sur les résultats 006. Ces surfaces gardent leur provenance.

## Autres chantiers

Le Studio 3D dispose d’un graphe de matériau éditable. Les sources constantes, damier, carbone et onde se combinent avec multiplication, mélange et inversion. Les sorties PBR passent par le calcul des cartes, les calques peints et le moteur de rendu existants. Les graphes se sauvegardent dans les projets. Les textures glTF restent standard. [Architecture des matériaux ArmorPaint](https://armorpaint.org/manual/)

Model Finder recherche dans la catégorie automobile de Sketchfab et accepte un retour OAuth HTTPS ou un retour local enregistré à l’avance auprès de Sketchfab. Le téléchargement tente la livraison GLB puis l’archive glTF disponible. L’asset mis en cache préserve l’attribution et la licence. La recherche publique et le retour OAuth local sont testables indépendamment. Le téléchargement de bout en bout avec un compte requiert une configuration Sketchfab enregistrée et un compte autorisé. [OAuth Sketchfab](https://sketchfab.com/developers/oauth) · [API de téléchargement](https://sketchfab.com/developers/download-api/downloading-models)

La Release Windows se trouve dans `E:\OpenDarkLivery\Development\desktop-runtime\release-odl-automesh-006`. Les captures, métriques JSON, projets ODL texturés et journaux de tests sont sous `E:\OpenDarkLivery\Development\qualification\ODL-AUTOMESH-006`. Linux et macOS restent à qualifier sur leurs systèmes.
