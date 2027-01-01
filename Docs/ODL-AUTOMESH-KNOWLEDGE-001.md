# Bibliothèque automobile native

ODL embarque `VehicleKnowledge.json` avec les catalogues des simulateurs. Les fiches sont identifiées par le jeu et l’identifiant canonique du catalogue. Les alias du jeu passent par la résolution existante. Les ajouts structurés utilisent `WorkshopCatalog.SaveKnowledge` dans le même `workshop-catalog.json` que les ressources de l’atelier. La fusion s’effectue par identifiant de cote, repère, section, gabarit, panneau et jonction. Les entrées locales persistent après la réouverture et restent prioritaires sur les entrées embarquées de même identifiant. Les gabarits LibreCorsa viennent directement de `LibreCorsaProfile`.

Le parcours AutoMesh charge l’empattement et la source dès l’ouverture de la calibration. Les cotes choisies pour le moteur alimentent le profil de forme après conversion en mètres. Les degrés restent des degrés. UV Match peut présélectionner un matériau peuplé d’UV lorsque l’empreinte du guide, la taille et le nom du matériau concordent. Les associations de modèles restent soumises au parcours habituel de qualification. Les fichiers de simulation restent dans leurs emplacements respectifs.

| Simulateur | Fiches initiales | Ancrage documentaire |
|---|---|---|
| Le Mans Ultimate | Porsche 911 RSR-19 et Corvette Z06 LMGT3.R | Deux PSD locaux. Cotes Porsche constructeur et valeurs auxiliaires de la GT3.R distinctes de la variante WEC. |
| Assetto Corsa Rally | Peugeot 306 II Maxi et Alpine A110 Groupe 4 | PNG Body Steam identifiés par empreinte. Windows séparé pour la 306. |
| Assetto Corsa EVO | Porsche 911 GT3 Cup 992 et Mazda MX-5 NA 1994 | PSD Porsche inspecté. Dossier Mazda identifié dans la nomenclature Kunos utilisée par ODL. La copie Mazda reste à vérifier. |
| Automobilista 2 | Mercedes-AMG GT3 Evo et Caterham 620R | Sources Reiza et constructeur. Dimensions Caterham attachées au châssis S3. |
| iRacing | Global Mazda MX-5 Cup et Ray FF1600 | Archives iRacing et manuel Mazda. Le Ray est identifié par `raygr22`, avec empattement inconnu. |

Chaque valeur porte son état, sa source et, lorsqu’ils sont disponibles, sa définition de mesure et son incertitude. Le repère XYZ est en mètres, X latéral, Y vertical, Z vers l’avant et centre longitudinal entre les essieux. Les adresses de filaire sont en pixels depuis le coin supérieur gauche. Une composante inconnue d’un repère peut rester vide. Les positions des roues calculées à partir de la demi-voie et du demi-empattement de la Peugeot laissent la hauteur ouverte.

## Peugeot 306 Maxi

L’empattement de 2 580 mm est documenté pour la S16 de base par la FIA et également publié pour la Maxi 1997. Les 3 995 mm et les porte-à-faux 780/635 mm restent des cotes S16 de base. La largeur publiée de 1 835 mm et les voies 1 647/1 628 mm donnent des références à vérifier sur la variante Rally. Les champs de largeur de l’extension 25/03 VK sont vides et ses deux cotes locales de 155 mm concernent la partie A du kit. Les 112/230 mm de Peugeot Sport sont les hauteurs aux points de mesure 30A du réglage asphalte non bosselé. L’extension 24/18 VO concerne le pare-pierre du frein arrière. Les largeurs d’ailes et l’inclinaison du pare-brise de Rally restent inconnues. [FIA A-5510](https://historicdb.fia.com/sites/default/files/car_attachment/1601048401/homologation_form_number_5510_group_a.pdf#page=129) · [Notice Peugeot Sport](https://saxo.morgendagenshelte.dk/files/peugeot-sport/306/306-maxi/carrosserie%20306%20Maxi%20V2.pdf) · [Fiche technique de variante](https://tech-racingcars.wikidot.com/peugeot-306-ii-maxi)

Le traceur natif a traité les deux PNG officiels en 4 096 × 4 096. Les comptages décrivent la topologie visible du raster, avec ses ouvertures et les jonctions de traits à contrôler.

| Atlas | Sommets du tracé | Arêtes de face distinctes | Faces bornées | Composantes | Extrémités ouvertes |
|---|---:|---:|---:|---:|---:|
| Body | 275 553 | 315 577 | 39 897 | 135 | 10 |
| Windows | 54 568 | 56 260 | 1 688 | 6 | 0 |

Le prototype assemble 22 surfaces texturées, dont les six vitrages, avec 55 182 triangles texturés. Les optiques, les grilles, les supports et les roues sont des volumes d’estimation distincts. Les deux ouvertures sélectionnées du hayon et du bouclier avant sont découpées depuis leurs anneaux observés. Le contour du filaire reste la frontière UV de chaque panneau. Deux jonctions vitrées partagent leur bord géométrique dans l’essai. La séparation capot et baie est modélisée avec 15 mm entre les bords de référence, en attente d’une mesure réelle. L’identification de la bande UV attribuée à l’aileron reste à vérifier.

Le premier rendu présentait des jours importants autour des faces avant et arrière. La reprise a ajouté les optiques, les grilles et les supports de l’aileron, ajusté le nez du capot et augmenté le galbe des ailes avant. La largeur de la carrosserie est passée de **1 785 à 1 831 mm**, vers l’ancre documentaire de 1 835 mm. Cette largeur a participé au réglage et les vues presse non calibrées servent de référence visuelle indépendante. Les passages de roues, la jonction des flancs aux boucliers et les profondeurs des vitrages restent à mesurer. Le candidat RBR 1998 précédemment examiné donne 2 518 mm d’empattement et 1 890 mm de largeur. Ces écarts et la variante différente limitent son usage à la comparaison locale. [Vues Rally](https://assettocorsa.gg/assetto-corsa-rally-ea-04-out-now/) · [Rapport comparatif](ODL-SIMULATEURS-UV-3D-005.md#peugeot-306-ii-maxi-kit-car)

## Géométrie différentielle et validations

Les panneaux sont des produits tensoriels bicubiques (S(u,v)=Σᵢⱼ Bᵢ(u)Bⱼ(v)Pᵢⱼ). Le fit multivue résout les moindres carrés sur XYZ et conserve les adresses UV des observations. Une pénalité de secondes différences stabilise les régions peu observées dans le banc de trois panneaux. Un réseau de contrôle partagé donne une continuité de position sur les arêtes convenues. Les arêtes et séparations réelles sont documentées comme recouvrement, jeu ou liaison inconnue selon la preuve. Les valeurs de Jacobien et les aires physiques par pixel sont calculées séparément des mesures de recouvrement UV.

Le moteur natif calcule (E=S_u·S_u), (F=S_u·S_v), (G=S_v·S_v), puis (L=N·S_{uu}), (M=N·S_{uv}), (N_2=N·S_{vv}) à partir de la normale unitaire (N). Il en déduit (H=(GL-2FM+EN_2)/(2(EG-F²))), (K=(LN_2-M²)/(EG-F²)) et les deux courbures (H±√(H²-K)), en m⁻¹. Le rayon vaut l’inverse de la valeur absolue de la courbure. Un rayon plan ou une base tangentielle dégénérée est signalé sans valeur numérique. Les courbures mesurées sur le premier GLB caractérisent ses surfaces estimées. [Quantités géométriques de libigl](https://libigl.github.io/tutorial/#discrete-geometric-quantities-and-operators) · [Ajustement B-spline découpé de PCL](https://pointclouds.org/documentation/tutorials/bspline_fitting.html)

Dans le banc synthétique 005, l’erreur 3D P95 de la vue réservée est passée de 2,66 à 2,50 mm. Les métriques de rendu géométrique du lot actuel restent distinctes de ce banc et des observations en jeu.

## Acquisition Rally

Sur le Bureau 2, sélectionner `ODL-Mire-Body-306` dans **My Liveries**. Commencer par un PNG original en trois-quarts avant haut pour mesurer la lisibilité et la répartition des codes. Pour la profondeur, acquérir au moins deux poses calibrées avec des coins communs et conserver une autre pose comme contrôle. `automesh_rally_306_marker.py` accepte les images avec `--capture`. L’option `--cameras` accepte un JSON contenant `unit` égal à `m`, une `source` et un dictionnaire `views` indexé par nom exact de PNG. Chaque vue donne une matrice `projection` 3 × 4 orientée vers la profondeur positive et peut porter `holdout: true`. La triangulation élimine les faibles angles et les écarts de reprojection excessifs. Les coins des vues réservées ne participent pas à l’estimation de XYZ. Le Body ne fournit pas d’adresses de mire sur les vitrages, qui demandent leurs propres silhouettes ou repères.

Les sorties du lot se trouvent dans `artifacts/simulateurs-uv-3d-005/recherche-automesh/`. Le GLB de carrosserie peut être ouvert dans le Studio. La calibration réelle, la comparaison des décors en jeu et la validation visuelle du propriétaire restent à réaliser.
