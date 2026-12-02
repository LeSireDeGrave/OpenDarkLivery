# ODL-AUTOMESH-004

## Utilisation

Dans un projet véhicule, ouvrez **Ressources et aperçu 3D**, puis **Reconstruire le véhicule en 3D**. Pour un véhicule indépendant, choisissez **Reconstruire depuis un gabarit UV** à l’accueil et importez le PNG du gabarit. La mire et les captures suffisent pour lancer le calcul. Un modèle externe ou Blender est facultatif.

Importez les images de calibration par pose. Pour compléter le volume, ajoutez `silhouette.png`, avec le véhicule en blanc et le fond en noir. L’image facultative `reference-couleur.png` doit avoir le même cadrage et la même résolution que l’ancre. Réservez des vues indépendantes avant de reconstruire. Le calcul utilise un empattement sourcé et des caméras perspectives importées ou estimées avec COLMAP. Pour les simulateurs, l’assistant conserve ses mécanismes d’autorisation, d’installation temporaire et de restauration de la livrée.

Le résultat est associé au projet et ouvert dans le Studio. Le GLB de fusion contient la carrosserie peignable et la géométrie de complément. La bibliothèque mémorise le modèle du projet. Les sorties de travail contiennent aussi le GLB des seules observations, le nuage UV, la comparaison des projections et le rapport de fusion.

## Géométrie, matériaux et UV

Les deux maillages utilisent le repère métrique de la calibration. L’enveloppe est extraite par décomposition cohérente en tétraèdres, puis légèrement lissée. La fusion découpe les recouvrements proches de la surface mesurée. Elle écarte aussi les fragments qui occultent une surface soutenue par des codes UV dans deux poses d’ajustement distinctes. Les raccords ajustent les sommets de l’enveloppe et relient des arêtes compatibles. Les contrôles locaux filtrent les triangles retournés, dégénérés et les jonctions à plus de deux faces. Les raccords qui restent ouverts figurent dans `fusion.json`. La mise en correspondance par fermeture de bords s’inspire des travaux de Turk et Levoy. [Zippered Polygon Meshes from Range Images](https://graphics.stanford.edu/papers/zipper/)

Le GLB conserve la provenance par primitive. Seules les primitives `ObservedUv` déclarent `TEXCOORD_0` comme observé. Les primitives `ReconstructedJoin` et `ApproximateEnvelope` utilisent des matériaux de présentation. Dans le parcours UV Match, l’adaptation écrit les coordonnées dans un autre canal et signale son numéro dans `odlUvMatchSet`. Le jeu observé reste repéré par `odlObservedUvSet`. Les fichiers de gabarit et les textures de livraison du simulateur conservent leur format et leur circuit d’export.

La reconnaissance associe des parties candidates aux triangles à partir des dimensions, des essieux, des orientations et, si disponibles, des couleurs visibles dans plusieurs vues. Les étiquettes comportent les indices utilisés et un score heuristique. L’apparence de présentation combine peinture, verre, caoutchouc, métal, carbone, plastique et optiques. La calibration identifie le support de la livrée. Une capture couleur laisse incertaine la composition physique du matériau. Les scores s’interprètent comme des indices de classement, sans étalonnage statistique.

PartSLIP projette des détections 2D et les regroupe en régions 3D par vote. Il fournit une piste pour renforcer les petites pièces lorsque des références annotées existent. Cette version utilise la géométrie calibrée et les votes couleur, avec un exécutable autonome et sans poids de modèle supplémentaires. [PartSLIP](https://openaccess.thecvf.com/content/CVPR2023/html/Liu_PartSLIP_Low-Shot_Part_Segmentation_for_3D_Point_Clouds_via_Pretrained_CVPR_2023_paper.html)

## Studio 3D et Model Finder

Le rendu ODL réutilise l’éclairage HDRI et les réflexions de la première intégration ArmorPaint. Le vernis expose désormais la rugosité lue dans le GLB et modifie son propre reflet sur GPU et CPU. Le carbone de présentation utilise un tissage procédural en coordonnées du modèle, avec atténuation selon la taille à l’écran. Le vitrage estimé utilise une transmission visuelle par transparence alpha. L’éditeur nodal et la peinture indépendante des canaux PBR restent à intégrer. [Intégration ArmorPaint initiale](ODL-3D-ARMORPAINT-001.md) · [Extension glTF du vernis](https://github.com/KhronosGroup/glTF/tree/main/extensions/2.0/Khronos/KHR_materials_clearcoat)

Le Model Finder propose une recherche locale par nom et type. Les trois entrées affichent auteur, licence et source. Le téléchargement est HTTPS et la vérification compare le SHA-256 du GLB avant l’import dans Studio ou le passage vers la comparaison UV. Le catalogue est facultatif pour AutoMesh.

## Qualification

Executive Sedan, Boxy Off-Roader et GT Race Car sont des modèles indépendants de vinish.dev sous CC BY 4.0. La GT est une conception générique de compétition. Les GLB de référence conservent la géométrie originale et reçoivent un atlas de qualification xatlas. Le moteur obtient les captures, les silhouettes, les références couleur, les repères des essieux et les caméras de rendu calibrées. La géométrie originale sert uniquement à calculer les mesures de vérité terrain. Le résultat ne mesure pas l’erreur additionnelle due à une estimation de caméra ou à l’éclairage d’un simulateur. La recette utilise 25 poses d’ajustement et quatre contrôles indépendants communs à 003 et 004. Les actifs LMU sont hors recette. [Véhicules routiers](https://vinish.dev/free-3d-models/realistic-cars) · [Véhicules de compétition](https://vinish.dev/free-3d-models/racing) · [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)

Les JSON de recette détaillent le recouvrement par vue, les cellules UV visibles, la reprojection, la continuité et la distance bidirectionnelle à la référence. La mesure de couverture à 25 mm pondère trois échantillons par triangle de référence par son aire. Elle prend en compte la géométrie complète, y compris les replis peu observables. Les distances du résultat vers la référence séparent surfaces observées, raccords et enveloppe. Les rendus Studio exportent les mêmes deux cadrages pour chaque version. Les projets ODL embarquent la géométrie et la livrée de qualification.

| Véhicule | Silhouette complète 003 → 004 | Silhouette peinte 003 → 004 | Couverture de la référence à 25 mm 003 → 004 | Triangles UV identiques |
|---|---:|---:|---:|---:|
| Executive Sedan | 70,9 → 99,0 % | 82,4 → 90,2 % | 17,6 → 28,2 % | 40 893 |
| Boxy Off-Roader | 52,5 → 97,6 % | 66,9 → 72,1 % | 14,7 → 29,9 % | 27 638 |
| GT Race Car | 66,6 → 98,7 % | 88,8 → 93,4 % | 27,6 → 46,2 % | 53 208 |

| Véhicule | Écart médian observé / raccord / enveloppe | Écart P95 de l’enveloppe | Longueur des bords ouverts 003 → 004 | Calcul enveloppe + fusion |
|---|---:|---:|---:|---:|
| Executive Sedan | 0,20 / 3,31 / 39,17 mm | 214 mm | 191 → 317 m | 4,0 s |
| Boxy Off-Roader | 0,28 / 4,27 / 33,91 mm | 221 mm | 278 → 587 m | 4,6 s |
| GT Race Car | 0,17 / 4,30 / 29,07 mm | 195 mm | 136 → 262 m | 4,8 s |

Le calcul chronométré exclut le décodage de la mire, la calibration et l’écriture des livrables. Il utilise un pas d’enveloppe de 25 mm. Les trois résultats ont zéro arête à plus de deux faces selon l’égalité exacte des positions, et conservent des bords ouverts. Le nombre de cellules UV visibles sur les quatre contrôles diminue malgré la hausse du recouvrement des silhouettes peintes. L’occultation résiduelle est plus forte sur le Boxy Off-Roader (27 411 → 23 259 cellules cumulées). La reprojection RMS moyenne des correspondances visibles en 004 se situe entre 0,37 et 0,58 px. Les rendus montrent encore des irrégularités autour des roues, des optiques et des jonctions avec les pare-chocs.

La qualification Windows se trouve dans `E:\OpenDarkLivery\Development\qualification\ODL-AUTOMESH-004\version-release`. Chaque dossier véhicule contient `cameras-connues\fusion.json`, `reconstruction-fusion.odl`, le GLB texturé et les captures. La distribution est dans `E:\OpenDarkLivery\Development\desktop-runtime\release-odl-automesh-004`.
