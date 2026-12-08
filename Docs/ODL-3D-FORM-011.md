# ODL-3D-FORM-011

## Parcours Porsche et Peugeot

Le compte rendu utilisateur du 8 décembre confirme l’affichage de la livrée Peugeot dans Assetto Corsa Rally, dans le sélecteur, au parc d’assistance et au départ de la spéciale. Il rejette la fidélité visuelle du modèle Porsche. Les anciennes vues Porsche restent consultables sous `E:\OpenDarkLivery\Development\qualification\ODL-AUTOMESH-002\validation-release`.

`Créer depuis un modèle 3D` génère le guide de Studio à la taille choisie, fixée initialement à 1 024 × 1 024 px. `Reconstruire un véhicule 3D indépendant` prend pour guide le PNG fourni. Ces parcours produisent un projet `studio3d`. Pour LMU, ouvrir ou créer la livrée de la **Porsche 911 RSR-19 GTE** puis lancer `Reconstruire le véhicule en 3D` dans son atelier. Le projet de reprise et la mire restent liés au guide d’origine par l’identifiant du véhicule, les dimensions et l’empreinte du guide. La recette vérifie 4 096 × 4 096 px pour les projets réels Porsche et Peugeot.

Le profil Porsche reprend les cotes 2019 publiées par Porsche, dont l’empattement de 2,513 m et les dimensions nominales des pneus. La longueur constructeur de 4,593 m exclut les appendices. Le profil de la compacte Rally utilise les largeurs aux ailes du kit FIA 11/01 VK comme estimations transférables. Les cotes sans source restent inconnues dans le profil véhicule. La base familiale exportée indique les proportions estimées qu’elle utilise. [Fiche Porsche](https://newsroom.porsche.com/en_AU/motorsports/media-guide/race-cars/porsche-911-rsr.html) · [Homologation FIA A-5510](https://historicdb.fia.com/sites/default/files/car_attachment/1601048401/homologation_form_number_5510_group_n.pdf)

Les pistes de géométrie externe restent en examen. L’annonce Porsche 2020 de Keijibi ne suffit pas à établir l’origine du maillage ni son atlas. La Porsche 2019 de TurboSquid est proposée avec des restrictions éditoriales. L’EVO 2 de Totic66 cite DiRT 4 comme source de la géométrie. Aucun de ces actifs n’a été associé à une livrée de simulateur. [Porsche 2020](https://sketchfab.com/3d-models/porsche-911-rsr-gte-2020-8ed2267ab5a745f695e4ea9bf0272712) · [Porsche 2019](https://www.turbosquid.com/3d-models/3d-porsche-911-rsr-2019-gt3-gtlm-2014928) · [Peugeot EVO 2](https://www.patreon.com/Totic66/posts/peugeot-306-maxi-74495018)

## Construction et correction

Le mode **011 · Pièces calibrées et cotes automobiles** conserve les panneaux UV du 009 et utilise le 010 pour les compléments. Il triangule le centre de chaque roue dans les poses d’ajustement, puis construit les profils de pneus et de jantes à partir des cotes disponibles. Les contours complets annotés d’une pièce délimitent un volume depuis plusieurs caméras calibrées. Le contour du volume exploite les transitions sous-pixel des masques. Les parties qui intersectent ou masquent la peinture sont écartées. L’option de hauteur hors tout, utilisée dans la recette, retire les compléments au-dessus du toit ou sous le plan des roues si la hauteur et les pneus sont documentés. Les vues réservées au contrôle sont exclues de ces calculs. [Méthode d’enveloppe visuelle et limites](https://www.researchgate.net/publication/3192242_The_Visual_Hull_Concept_for_Silhouette-Based_Image_Understanding)

Sept familles fournissent des bases de forme réutilisables à sections raccordées. Les cotes et leur provenance sont éditables et enregistrées pour le véhicule et son guide. Les bases n’ont pas d’UV de simulateur. Les affectations de matériau et de pièce s’appuient sur les preuves entrées dans la session. Les pièces insuffisamment observées conservent leur état approximatif. Le mode 010 reste accessible et le 011 conserve le 010 lorsqu’aucune pièce supplémentaire ne peut être placée.

La correction native sélectionne le sommet, l’arête, la face ou le panneau. Le déplacement se propage en fonction de la distance sur le maillage. Une cage à huit points déforme le panneau par interpolation et des ancrages maintiennent certains sommets fixes. La symétrie s’applique aux correspondances métriques trouvées. Le contrôle rejette les faces écrasées ou retournées et recalcule les normales locales. La sculpture permet d’annuler et de rétablir les passes, avec une référence semi-transparente alignée à l’aide de la caméra du Studio. Le modèle corrigé est conservé dans le projet et la bibliothèque pour le même atlas.

Deux matériaux d’optiques du 011 utilisent un vernis diélectrique glTF `KHR_materials_clearcoat`. Le Studio conserve son rendu natif avec repli CPU. Le comparatif géométrique utilise le même cadrage et le même éclairage pour chaque version.

## Comparatif sur la GT de compétition sous licence

La géométrie de référence, **GT Race Car de vinish.dev**, sert au rendu de la mire et des contours de pièces et à la mesure. Le 011 ne reçoit que les cotes, les poses, la mire et les masques de réglage. Quatre vues distinctes servent au calcul des résultats. Les sept planches de comparaison utilisent un cadrage commun et montrent aussi la référence. [Source du GLB sous CC BY 4.0](https://vinish.dev/free-3d-models/racing)

| Mesure | 009 | 010 | 011 avec hauteur |
|---|---:|---:|---:|
| Extérieur sans UV de peinture à moins de 10 mm | 1,89 % | 31,57 % | 38,73 % |
| Surface peignable à moins de 10 mm | 99,50 % | 99,50 % | 99,50 % |
| IoU de silhouette sur les quatre vues | 68,57 % | 96,44 % | 93,89 % |
| Hauteur totale pour 1,477 m sur la référence | 1,319 m | 1,682 m | 1,496 m |
| Longueur totale pour 4,860 m sur la référence | 4,764 m | 4,875 m | 4,875 m |
| Largeur totale pour 2,170 m sur la référence | 2,167 m | 2,167 m | 2,167 m |
| Placement RMS des décorations | 0,3800 px | 0,3774 px | 0,3775 px |
| Orientation médiane des décorations | 5,43° | 5,43° | 5,43° |
| Facteur d’échelle médian | 0,9966 | 0,9969 | 0,9969 |
| Cellules UV visibles | 58 452 | 57 919 | 57 950 |
| Raccords, p95 sur 608 paires valides | 6,02 mm | 6,02 mm | 6,02 mm |

| Pièce | Écart médian 009 / 010 / 011 | Écart p95 009 / 010 / 011 |
|---|---:|---:|
| Pneumatiques | 194,45 / 52,90 / 5,91 mm | 417,21 / 272,72 / 67,78 mm |
| Pare-brise | 126,65 / 19,56 / 4,36 mm | 254,71 / 97,21 / 12,15 mm |
| Feux arrière | 8,06 / 7,62 / 2,05 mm | 21,47 / 15,56 / 8,57 mm |
| Phares | 47,17 / 3,61 / 1,25 mm | 101,67 / 8,67 / 12,36 mm |

Les quatre centres de roue ont un écart inférieur à 0,001 mm dans ce banc à caméras de rendu connues. Le rapport donne aussi les normales au voisinage du pare-brise. La médiane s’améliore de 31,3° à 25,8° avec huit faces appariées sur huit au lieu de cinq, tandis que le p95 s’accroît sur cet ensemble plus étendu. Les raccords UV sont identiques et aucune arête non-manifold n’a été détectée. Les bords ouverts, l’écart local des phares et la perte d’IoU avec la contrainte de hauteur restent visibles. Le rendu et ces mesures ne qualifient ni la Porsche LMU ni la Peugeot Rally.

Les projets éditables `atelier-010.odl` et `atelier-011.odl`, les sept PNG et le détail des mesures se trouvent dans le dossier `forme-011` de la recette sous `E:\OpenDarkLivery\Development\qualification\ODL-3D-FORM-011\livraison`. Le dossier `preparation-simulateurs` contient le projet LMU de reprise, les deux profils de cotes et une compacte de rallye familiale éditable, sans affectation à l’atlas Peugeot.
