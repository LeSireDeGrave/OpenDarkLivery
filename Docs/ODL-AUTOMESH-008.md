# ODL-AUTOMESH-008

## Utilisation

Dans **Reconstruire le véhicule en 3D**, choisir **008 · Hybride et profondeur IA locale**. Les modes antérieurs restent accessibles, avec 007 comme choix initial. Le moteur part de la fusion 007 et de ses caméras calibrées à l’échelle. Il peut aussi exploiter un nuage COLMAP orienté, fourni dans le repère du projet, et des cartes de profondeur stéréo calibrées. Le filaire UV contribue à la reconstruction de panneaux, à leur déformation et à l’alignement de leurs bords sur des coutures mesurées lorsque les correspondances géométriques et UV concordent.

La case **Profondeur IA locale (008)** lance un processus ONNX qui lit les images locales. Les captures réservées à la qualification sont exclues de ce traitement. L’option **Inférence CPU** permet le repli. La distribution Windows inclut un environnement facultatif dans `tools/AutoMeshAI` avec Python autonome, ONNX Runtime DirectML, le modèle et les notices de licence. Le service peut également utiliser un environnement local configuré par `ODL_AUTOMESH_AI_PYTHON`, `ODL_AUTOMESH_AI_SCRIPT` et `ODL_AUTOMESH_AI_MODEL`. Le mode hybride fonctionne quand ce composant est absent. Le flux ne requiert ni Blender, ni CUDA, ni compte IA. La qualification de cette distribution porte sur Windows.

La profondeur relative est ajustée avec les observations UV triangulées et, lorsque disponible, la stéréo. Des groupes spatiaux de repères UV servent au contrôle. Chaque ajustement est comparé à un plan image. Un ajustement global insuffisant déclenche des essais régionaux sur des fenêtres recouvrantes. Une proposition issue de l’IA doit être cohérente depuis au moins trois directions de caméra et compatible avec la silhouette, l’échelle et les voisinages protégés. Les propositions fondées sur le nuage mesuré sont prioritaires.

Les faces mesurées, leurs UV et leurs raccords ancrés gardent leurs coordonnées. Les parties complétées portent une provenance distincte pour COLMAP et pour la profondeur IA. Le remplissage géométrique ne crée aucun UV vérifié. Le rapport `hybride-008.json` consigne les erreurs de calage, les régions acceptées, les éléments modifiés et les contrôles de continuité. Les contrôles incluent le retournement et l’étirement des triangles, les intersections avec la surface mesurée et les arêtes non-manifold.

## Composants locaux étudiés

| Composant | Usage évalué et décision | Licences et sources |
| --- | --- | --- |
| Depth Anything V2 Small | Profondeur relative. Exécuté sur les trois voitures, GPU DirectML et contrôle CPU. Inclus dans le module local facultatif. | Code et poids Small Apache-2.0. Les variantes plus grandes ont des poids CC BY-NC 4.0. [Projet](https://github.com/DepthAnything/Depth-Anything-V2), [conversion ONNX](https://huggingface.co/onnx-community/depth-anything-v2-small-ONNX), [DirectML](https://onnxruntime.ai/docs/execution-providers/DirectML-ExecutionProvider.html) |
| MiDaS v2.1 Small | Deuxième profondeur relative. Exécuté sur les mêmes captures, sur CPU. Conservé comme comparaison. | Dépôt MIT et checkpoint ONNX officiel. [Licence](https://github.com/isl-org/MiDaS/blob/master/LICENSE), [version officielle](https://github.com/isl-org/MiDaS/releases/tag/v2_1) |
| MoGe-2 Small | Prédiction de géométrie monoculaire et de normales. Étudié sur documentation. | Code MIT avec composants tiers, dont DINOv2 sous Apache-2.0. Checkpoint Small déclaré MIT. [Projet](https://github.com/microsoft/MoGe), [poids](https://huggingface.co/Ruicheng/moge-2-vits-normal) |
| VGGT, DUSt3R et MASt3R | Reconstruction et correspondances multivues, caméras ou nuages suivant le modèle. Étudiés sur documentation. Les conditions dépendent de la version des poids. | VGGT distingue un checkpoint commercial du checkpoint original. DUSt3R et MASt3R comportent des conditions non commerciales. [VGGT](https://github.com/facebookresearch/vggt), [licence VGGT](https://github.com/facebookresearch/vggt/blob/main/LICENSE.txt), [DUSt3R](https://github.com/naver/dust3r/blob/main/LICENSE), [notice MASt3R](https://github.com/naver/mast3r/blob/main/CHECKPOINTS_NOTICE) |
| TripoSR | Génération d’un maillage depuis une image et complétion de formes. Étudié sur documentation. Précision métrique des panneaux et fidélité UV non qualifiées. | Code et poids sous MIT. [Projet](https://github.com/VAST-AI-Research/TripoSR), [poids](https://huggingface.co/stabilityai/TripoSR) |
| SAM 2 et CLIP | SAM 2 produit des masques guidés et ne fournit pas la classe d’une pièce automobile. CLIP peut classer des familles proposées en texte. Étudiés sur documentation. Les tests ne justifient aucun changement du classement automobile existant. | SAM 2 publie code et checkpoints sous Apache-2.0. Le dépôt CLIP est sous MIT, les droits des poids n’ont pas été établis séparément pour cette livraison. [SAM 2](https://github.com/facebookresearch/sam2/blob/main/README.md#license), [CLIP](https://github.com/openai/CLIP) |

La distribution fige la révision `c3b67641fd837b2368757101311e5d21e511441e` de la conversion de Depth Anything V2 Small et consigne les empreintes des fichiers dans `tools/AutoMeshAI/origines.json`.

## Protocole de qualification

Executive Sedan, Boxy Off-Roader et GT Race Car sont rejoués avec les mêmes captures autorisées du cycle 007 et des caméras connues. Les originaux licenciés servent à la production des captures et aux mesures de référence. Le moteur de reconstruction reçoit les images, le filaire, les dimensions, les caméras et les produits photogrammétriques. Quatre vues de contrôle par voiture, avant, arrière, latérale et supérieure, sont exclues de la reconstruction et de l’inférence. Le test vérifie l’empreinte des images utilisées pour les deux modèles.

Le rapport `pertes-et-acquisition.json` sépare l’exposition optique, le décodage, les observations multivues, les cellules retenues, les nuages triangulé et COLMAP, le maillage avant fusion, la fusion et le modèle texturé. Il distingue l’extérieur peinturable, l’extérieur sans UV de peinture, les surfaces occultées et les zones encloses selon les directions sondées. Le rapport `qualification-hybride.json` compare le complément COLMAP puis l’ajout de Depth Anything et de MiDaS. La couverture mesure la part de surface de référence à moins de 10, 25 ou 50 mm du résultat. Les erreurs des motifs sur les vues indépendantes et la visibilité UV sont mesurées séparément. La recette vérifie l’égalité exacte des positions et UV des faces mesurées entre 007 et 008 et l’absence de nouvelles arêtes non-manifold.

L’inférence a porté sur 30 vues du Boxy et 31 vues par voiture pour la Sedan et la GT. Depth Anything a traité chaque série en 11 à 18 secondes sur la RTX 5070 avec DirectML. Le profil de la GT a compté 7 719 événements de nœuds DirectML et 1 054 d’ONNX Runtime sur CPU. La même série a pris 29,18 secondes en mode CPU. MiDaS a traité les mêmes séries en 2,73 à 4,62 secondes sur CPU.

La Release se trouve dans `E:/OpenDarkLivery/Development/desktop-runtime/release-odl-automesh-008`. Les preuves se trouvent dans `E:/OpenDarkLivery/Development/qualification/ODL-AUTOMESH-008`. Le dossier `recette` contient les résultats finaux et les projets par voiture. Le dossier `inference` contient les preuves de provenance des entrées et les profils. Le dossier `model-finder` contient le projet provenant du téléchargement et l’attribution associée.

Sur la GT, la surface extérieure peinte exposée est de 12,536 m². L’acquisition complémentaire ramène la surface exposée sans code décodé de 0,035 à 0,022 m². Le maillage 007 sans fusion couvre 27,61 % de toute la géométrie à 25 mm, après 27,72 % pour le nuage UV triangulé et 42,62 % pour le nuage COLMAP. La fusion remonte la couverture à 46,74 %. La pose de la livrée ne modifie pas cette couverture. Le rendu conserve les détails de la livrée sur le capot et les ailes, avec des compléments visibles autour des roues, du bas de caisse et de l’aileron.

## Résultats

Chaque triplet donne la couverture à 10, 25 et 50 mm, en pourcentage. La dernière colonne mesure uniquement la couverture des surfaces peinturables par des faces portant des UV. La variante 008 utilise COLMAP et Depth Anything.

| Véhicule | Géométrie 005 | Géométrie 007 | Géométrie 008 | Surfaces peinturables 007 et 008 |
| --- | ---: | ---: | ---: | ---: |
| Boxy Off-Roader | 22,28 / 30,94 / 46,99 | 22,54 / 31,04 / 47,26 | 22,60 / 31,08 / 47,27 | 94,93 / 99,27 / 99,78 |
| Executive Sedan | 23,80 / 28,88 / 40,46 | 24,08 / 29,39 / 41,03 | 24,12 / 29,41 / 41,05 | 98,92 / 99,60 / 99,79 |
| GT Race Car | 40,82 / 46,96 / 55,89 | 40,25 / 46,74 / 55,93 | 40,28 / 46,74 / 55,96 | 99,24 / 99,64 / 99,88 |

| Véhicule | IoU moyenne 005 / 007 / 008 | RMS motifs 007 / 008 | Régions Depth Anything | Régions MiDaS | Sommets modifiés par l’IA, Depth Anything / MiDaS |
| --- | ---: | ---: | ---: | ---: | ---: |
| Boxy Off-Roader | 97,666 % / 97,697 % / 97,695 % | 0,5864 / 0,5864 px | 240 / 721 | 81 / 789 | 181 / 164 |
| Executive Sedan | 98,999 % / 99,007 % / 99,006 % | 0,4435 / 0,4436 px | 303 / 690 | 91 / 863 | 261 / 20 |
| GT Race Car | 98,660 % / 98,633 % / 98,628 % | 0,3748 / 0,3750 px | 200 / 867 | 59 / 867 | 294 / 1 |

Le nombre d’arêtes ouvertes est identique à 007 pour chaque voiture. Il en reste 43 944 sur le Boxy, 16 733 sur la Sedan et 18 638 sur la GT. Aucune arête non-manifold n’a été introduite. Les résultats 008 conservent les positions et les UV mesurés. Sur la GT, la couverture à 10 mm reste inférieure à 005. À 10 mm, l’ajout de Depth Anything apporte au plus 0,017 point par rapport à la variante COLMAP seule. La qualification ne démontre aucun gain significatif de couverture utile à la livrée. C’est la raison du maintien de 007 comme choix initial et de l’usage facultatif de l’IA. La segmentation automobile et la complétion intégrale par IA restent au stade de l’évaluation.

## Model Finder et Studio

Le parcours **UV Match** accepte un GLB ou glTF de référence autorisé avec un atlas. Le transfert s’appuie sur la correspondance géométrique des triangles et refuse les cas ambigus. La recette a téléchargé le GT Race Car depuis le catalogue de l’auteur, importé son GLB, associé 5 403 faces de peinture sur trois matériaux et ouvert un projet Studio. La voiture et l’attribution CC BY 4.0 sont conservées dans la bibliothèque. La seconde récupération a réussi avec un transport réseau explicitement indisponible. La recette authentifiée Sketchfab attend une configuration OAuth. [Catalogue GT Race Car](https://vinish.dev/free-3d-models/racing), [licence CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)

Le Studio applique un vernis Fresnel partagé par les chemins CPU et GPU. La teinte dépend de la source lumineuse et le substrat est atténué selon la part réfléchie par le vernis. L’environnement HDR participe aux reflets selon la rugosité. Le lobe de vernis est omis quand son intensité vaut zéro. Les matériaux nodaux, les canaux PBR et la sculpture restent accessibles dans le Studio natif. [Spécification glTF KHR_materials_clearcoat](https://github.com/KhronosGroup/glTF/tree/main/extensions/2.0/Khronos/KHR_materials_clearcoat)
