# ODL-3D-FORM-014

Le lot prolonge le travail FORM-012 sur les surfaces courbes. Les validations de pièces indépendantes et la qualification UV surfacique figurent dans le bilan 012 à 018. [Consolidation](ODL-GIT-CONSOLIDATION-004.md)

## Construction

Le dialogue de reconstruction AutoMesh propose le mode **014 · Courbes directrices et panneaux paramétriques**. Il utilise le filaire tracé aux dimensions du gabarit. Un panneau associe un contour UV à une surface Bézier bicubique en mètres. Ses quatre lignes et quatre colonnes sont des courbes de contrôle. Les bords sont interpolés et les courbes internes contrôlent la forme de la surface. Le découpage conserve l’adresse UV des sommets du contour et la triangulation affine les triangles là où la surface s’écarte de leur approximation plane.

L’ajustement automatique résout les coefficients du réseau à partir des observations UV triangulées. Une observation sur cinq est réservée à la vérification, puis le réseau est vérifié sur l’ensemble des observations du contour avec une tolérance maximale de 6 mm et un contrôle de l’orientation des normales. La distribution des observations doit couvrir les sections et le voisinage du contour. Les projections des vues de contrôle restent exclues de la construction. Le pipeline conserve le maillage mesuré et retire du panneau proposé les triangles qui recouvrent des UV observés, croisent une surface mesurée ou occultent les mesures. Les candidats doivent conserver la couverture de leur panneau de départ. Le rapport d’assemblage indique les retraits et la raison des rejets.

L’atelier est accessible par **Construire les panneaux paramétriques…** après vectorisation. Il affiche le contour UV et le réseau dans les projections de dessus, de profil et de face. La couleur des courbes représente la valeur absolue de la courbure moyenne. Le réseau peut être entré en coordonnées X Y Z, modifié par point, par section ou par cage entière, puis réfléchi autour de X = 0 vers un autre contour. Le raccord de deux bords complets peut partager la position et les dérivées d’ordres un et deux de leurs surfaces, avec inversion du sens du bord si nécessaire. Après un changement des points voisins du raccord, réappliquer le raccord recalcule leurs dérivées. Le contrôle final porte sur le maillage découpé et assemblé.

Les opérations appliquées dans le dialogue sont annulables et rétablissables. La construction est enregistrée dans la session et exportable en JSON. Le fichier est lié au véhicule, au gabarit et à l’empreinte du filaire tracé. Un modèle retenu passe par la bibliothèque AutoMesh existante et peut être associé aux futurs projets du même véhicule et du même atlas. Les modes 010, 011 et 012 restent disponibles. La forme documentaire et les cotes automobiles des lots antérieurs restent utilisables.

## Bibliothèques et rendu

- **Clipper2** fournit la triangulation de Delaunay contrainte pour des contours explicites. Le 014 réutilise la topologie du filaire ODL et l’affine dans le domaine UV. Cette voie conserve les sommets fournis et les correspondances déjà employées pour les panneaux 010–012. [Documentation Clipper2](https://www.angusj.com/clipper2/Docs/Units/Clipper.Triangulation/_Body.htm)
- **Open CASCADE Technology** propose des lofts, des surfaces NURBS et des outils d’assemblage B-rep. Le déploiement impliquerait des binaires natifs par plateforme et le suivi de la LGPL 2.1 et de son exception. [Open CASCADE](https://github.com/Open-Cascade-SAS/OCCT)
- **verb** propose des dérivées, des lofts NURBS et un maillage adaptatif. Sa distribution Haxe et JavaScript demanderait une couche d’intégration pour l’atelier .NET d’ODL. **TinySpline** cible principalement les courbes et dispose d’une interface C#. Le 014 s’appuie sur la base de Bernstein et la résolution déjà utilisée dans le 012 pour rester dans le moteur .NET. [verb](https://github.com/pboyer/verb) · [TinySpline](https://github.com/msteinbeck/tinyspline)
- Le Studio continue d’utiliser les techniques ArmorPaint déjà intégrées et ses chemins de rendu GPU et CPU. Les planches de comparaison utilisent un gris neutre, une caméra et un éclairage fixes par angle. [Intégration ArmorPaint](ODL-3D-ARMORPAINT-001.md)

## Model Finder et UV Match

Les deux fiches BMW M Hybrid V8, dans Le Mans Ultimate et Automobilista 2, affichent le dossier technique BMW et une piste de maillage vecarz. La fiche du maillage affiche CC BY et crédite un tiers. La provenance du maillage initial, les droits d’adaptation et la correspondance avec chaque gabarit restent à établir. Pour la Peugeot 306 Maxi Kit Car et la Porsche 911 RSR-19, les variantes exactes et les droits des maillages disponibles restent à confirmer. Le comparatif utilise uniquement les actifs de vinish.dev sous CC BY 4.0. [BMW Motorsport](https://www.press.bmwgroup.com/global/article/detail/T0407839EN/bmw-m-hybrid-v8%3A-bmw-m-motorsport-media-guide?language=en) · [Fiche vecarz](https://sketchfab.com/3d-models/bmw-m-hybrid-v8-wwwvecarzcom-beac4b9b7cb9407d865fa4ad3c4ee60b) · [Peugeot dans Assetto Corsa Rally](https://assettocorsa.gg/assetto-corsa-rally-ea-04-out-now/) · [Fiche Porsche](https://sketchfab.com/3d-models/porsche-911-rsr-gte-2020-8ed2267ab5a745f695e4ea9bf0272712)

## Qualification

Le banc utilise la GT Race Car et l’Executive Sedan de vinish.dev. La berline est le véhicule de contrôle du 014. Les quatre variantes reçoivent les mêmes observations calibrées et les mêmes contours d’îlots, obtenus depuis l’atlas autorisé du banc. Les rendus comparent la référence et les quatre méthodes sous sept angles. Les JSON donnent les dimensions, les écarts surfaciques par pièce, la variation angulaire des normales sur des paires contiguës, les raccords UV et le placement de la décoration sur quatre vues réservées. Les planches grises et les mesures de décoration emploient des sorties distinctes. [GT Race Car](https://vinish.dev/free-3d-models/racing) · [Executive Sedan](https://vinish.dev/free-3d-models/realistic-cars) · [Licence CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)

La recette Windows s’active avec `ODL_PARAMETRIC_BENCHMARK=1`, `ODL_DENSE_BENCHMARK_ASSETS` pointant sur les deux dossiers d’actifs préparés et `ODL_DENSE_BENCHMARK_OUTPUT` sur le dossier de résultats. Lancer `ReconstructIndependentVehicleFromRenderedCalibrationOnly` pour `gt-race-car` et `executive-sedan`. Les fichiers `construction-014.json` et `qualification-forme-014.json` distinguent le candidat mesuré de la version retenue. Les tests de géométrie vérifient également le découpage d’un contour oblique, l’affinage, les dérivées des raccords et la préservation des UV observés.

| Mesure | 010 | 011 | 012 | 014 |
|---|---:|---:|---:|---:|
| GT · IoU moyenne de silhouette | 96,85 % | 94,56 % | 94,58 % | 94,58 % |
| GT · hauteur pour 1,477 m sur la référence | 1,683 m | 1,497 m | 1,497 m | 1,497 m |
| GT · moyenne des RMS de placement des décorations | 0,376 px | 0,376 px | 0,376 px | 0,376 px |
| GT · écart p95 des raccords UV | 6,19 mm | 6,19 mm | 6,19 mm | 6,19 mm |
| Berline · IoU moyenne de silhouette | 97,77 % | 95,16 % | 95,21 % | 95,21 % |
| Berline · hauteur pour 1,498 m sur la référence | 1,638 m | 1,511 m | 1,511 m | 1,511 m |
| Berline · moyenne des RMS de placement des décorations | 0,444 px | 0,444 px | 0,444 px | 0,444 px |
| Berline · écart p95 des raccords UV | 5,61 mm | 5,61 mm | 5,61 mm | 5,61 mm |

Le 014 construit deux panneaux partiels sur la GT, soit 46 triangles après protection des observations. La silhouette, les proportions et la variation médiane des normales sur la carrosserie peignable sont au niveau du 012. L’assemblage candidat augmente de 0,385 m la longueur cumulée des bords ouverts et le contrôle conserve le 012. Sur la berline, les 468 contours donnent 453 cas insuffisamment couverts, 13 réseaux incompatibles avec les observations et deux surfaces singulières. Le 014 y conserve également le 012. Le 010 reste sélectionnable pour les cas où son enveloppe rend mieux la silhouette.

Le gain substantiel demandé reste à démontrer. Les contours de texture renseignent les limites dans l’atlas. Ils laissent indéterminées la profondeur et l’orientation aux bords quand les mesures ne couvrent que l’intérieur. Sur les panneaux GT ajustables, la protection des mesures permet de combler quelques zones, avec des bords découpés qui ne coïncident pas avec le maillage mesuré. Les résultats identifient les deux dépendances à lever pour chaque véhicule visé, avec des sections 3D autorisées de part et d’autre des raccords et des bords de découpe communs aux surfaces et aux triangles mesurés. Ce banc ne qualifie pas les modèles des simulateurs.

La Release Windows x64 est dans `E:/OpenDarkLivery/Development/bin/OpenDarkLivery.Candidate/Release/net10.0`. La recette a vérifié l’accueil et les deux onglets de calques avec les propriétés en dessous, sur les trois thèmes, ainsi que le passage entre GPU et CPU dans le Studio. Linux et macOS restent à vérifier sur leurs systèmes.
