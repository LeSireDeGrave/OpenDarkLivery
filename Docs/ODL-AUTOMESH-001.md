# ODL AutoMesh · Porsche 911 RSR-19 GTE

## Générer la voiture dans ODL

Ouvrir une livrée Porsche LMU préparée avec `Template_GTE_PorscheRSR.psd` en 4096 × 4096. Dans l’atelier, choisir **Générer la Porsche 3D**. AutoMesh lit le filaire et le calque technique **Mask(Disable for export)** du gabarit. La géométrie est générée en mémoire et incorporée au projet. La bibliothèque locale la réutilise pour le même véhicule et le même atlas.

La première génération part d’un profil GT et des dimensions Porsche. Les stations, courbures, ouvertures de roues et panneaux sont des paramètres de reconstruction. Le filaire fournit les arêtes et intersections observables sur l’atlas. Le masque permet d’isoler des surfaces connexes et d’échantillonner leurs contours. Une sélection `.odluv` revue localement peut affiner le contour de la pièce du même nom. AutoMesh triangule ses surfaces, calcule les normales et projette leurs sommets dans les emprises du gabarit.

Le résultat comporte capot, pavillon, portes, ailes, faces avant et arrière, vitrages, optiques, roues, aileron et diffuseur. Les panneaux raccordés à l’atlas reçoivent la livrée existante. Les pneus, vitrages et pièces sans emprise suffisamment identifiée utilisent des matériaux générés. Les commandes de l’atelier mixte, du Showroom, du pinceau 3D et du Studio Photo & Vidéo restent accessibles dans ODL. Les exports OBJ et GLB passent par le parcours 3D existant.

## Fidélité et références

Le niveau affiché de la Porsche livrée est **paramétrique**. La longueur de carrosserie de 4 593 mm, les largeurs avant et arrière de 2 042 et 2 050 mm et l’empattement de 2 513 mm proviennent de Porsche. La hauteur du pavillon, les rayons, les courbures et les affectations fines par panneau sont des estimations. Les contours du gabarit conservent leurs coordonnées, avec une projection par bandes qui demande une calibration pour reproduire des raccords locaux précis.

AutoMesh distingue le résultat paramétrique, les volumes affinés par références et les correspondances UV vérifiées. Le dernier niveau exige une preuve propre au simulateur. La structure des profils prévoit les familles GT, prototype, monoplace, rallye et tourisme. Le profil de génération livré concerne cette Porsche GT.

## Calibration et vues multiples

**Exporter la mire de calibration UV** écrit un TGA 4096 × 4096 et la table de coordonnées des repères dans un nouveau dossier. Les fichiers de la livrée et du jeu ne sont pas modifiés. Le rechargement éventuel dans le simulateur s’effectue séparément dans son parcours officiel, lorsque les conditions d’usage le permettent.

**Affiner avec des vues calibrées** accepte un fichier JSON `version: 1` avec `guideHash` et un tableau `views`. Pour chaque vue, renseigner `name`, `origin` et `target` en mètres sous forme `{ "x": 0, "y": 0, "z": 0 }`, `focalPixels`, `centerX`, `centerY` et un tableau `observations`. Le repère 3D utilise X en largeur, Y au-dessus du sol et Z positif vers l’avant. Une observation contient `landmark`, `x` et `y` en pixels. Les trois points de pavillon, `sommet-pavillon`, `pavillon-avant` et `pavillon-arriere`, demandent au moins deux vues de directions différentes. ODL triangule les rayons et affiche l’écart de reprojection avant application. Le profil de production reste paramétrique tant que cet affinement n’a pas été effectué sur des références autorisées.

OpenCV 4.5 et versions ultérieures proposent notamment des fonctions de calibration et de triangulation sous Apache 2.0. COLMAP fournit un pipeline de reconstruction à partir de correspondances et de poses, sous licence BSD pour sa bibliothèque. Le lot utilise sa propre triangulation de repères calibrés en C#. La détection automatique des silhouettes, l’estimation des caméras à partir des images et le calcul dense multivue restent des pistes distinctes.

[Dimensions officielles Porsche](https://newsroom.porsche.com/en_AU/motorsports/media-guide/race-cars/porsche-911-rsr.html) · [Guide officiel LMU](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate) · [Licence OpenCV](https://opencv.org/LICENSE/) · [Documentation COLMAP](https://colmap.github.io/) · [Licence COLMAP](https://github.com/colmap/colmap/blob/main/doc/license.rst)
