# ODL-3D-UV-TRANSFER-018

La commande existante **UV Match · Atlas d’un modèle de référence…** transfère désormais les coordonnées d’un atlas autorisé vers un maillage retriangulé dans le même repère. La méthode a franchi les contrôles de surface sur les deux véhicules de qualification jusqu’à la déformation légère. Elle couvre au mieux **24,9 %** de la surface peignable de référence sur les GLB TRELLIS. Cette couverture et les ruptures entre panneaux écartent leur usage pour une livrée complète. La GT Race Car et l’Executive Sedan servent à la qualification technique. Une Peugeot ou une Porsche de simulateur reste à qualifier.

## Moteur et causes de rejet

La recherche conserve la correspondance par coïncidence pour les faces qui partagent leurs sommets dans une tolérance de 0,08 mm. Pour les autres, un index de triangles trouve une surface proche dans un rayon de 12 mm. Le produit scalaire des normales doit dépasser 0,65. Le centre et les points intérieurs vérifient l’îlot et la cohérence du placement. Le moteur écarte les supports non peignables, les surfaces concurrentes ambiguës, les inversions et les déformations locales excessives. Un écart intérieur supérieur à 2 px sur l’atlas de contrôle de 1 024 px rejette la projection simple. Les options de la recette permettent de faire varier ces critères.

Les coordonnées aux sommets proviennent des triangles de référence par interpolation barycentrique. Une face qui traverse une couture peut être découpée lorsque les triangles de référence proches du plan couvrent entièrement et sans recouvrement la face candidate. Le découpage conserve la surface et duplique ses sommets le long de la couture pour que chaque côté garde ses propres coordonnées. Une couture non établie laisse la face sans coordonnées dans le nouveau canal. Les sous-faces peuvent être exportées sur les primitives glTF statiques à attributs interpolables. Les primitives avec squelette, cibles morphologiques ou attributs spéciaux peuvent recevoir les correspondances entières.

Le GLB conserve ses UV d’origine et ajoute un canal qui distingue les coïncidences, les projections et les découpes interpolées. Les faces non vérifiées gardent leurs matériaux et leurs canaux d’origine. Le GLB mémorise l’empreinte, le matériau, le canal et l’attribution de la référence lorsqu’elle est fournie. L’export de livrée utilise le nouveau canal uniquement sur les faces qui le possèdent. L’atelier conserve sa confirmation utilisateur du calage sur le gabarit avant de réutiliser un modèle pour un jeu.

La recette multivue projette les points dans les caméras calibrées d’ajustement, puis demande deux rayons de visibilité concordants sur le candidat et sur le même îlot de référence. Sur TRELLIS, elle retire des correspondances occultées sans rétablir les zones manquantes. Un essai séparé avec cinq repères connus sur un îlot de l’étape C a évalué une translation bornée à 6 mm et contrôlée sur 95 points distincts. L’erreur UV p95 est passée de 0,36 à 0,36 px sur la GT et de 0,33 à 0,25 px sur la berline. Le transfert ordinaire utilise le repère fourni. Les repères correspondants manquent pour appliquer ce recalage local aux GLB générés.

Le recalage de TRELLIS hérité du lot 017 aligne les axes et les dimensions globales. La différence de centre des boîtes mesurées est inférieure à 14 mm. Malgré ce recalage, **72 à 90 %** de la surface des maillages générés échoue au contrôle de distance suivant l’actif. Les normales incompatibles et les supports non peignables viennent ensuite. Les ambiguïtés et inversions sont minoritaires. Les coutures, même là où des triangles sont transférés, restent trop peu couvertes pour des bandes continues. La triangulation indépendante explique les échecs de l’ancien UV Match sur les étalons A à C. Les écarts de forme expliquent la majeure partie de l’échec restant sur TRELLIS.

## Recette A à D

La couverture est estimée depuis la **surface de référence**, avec sept échantillons pondérés par aire par triangle peignable. Une zone est utilisable si elle retrouve le même îlot avec un écart UV d’au plus 2 px sur 1 024 et un sens compatible. La mesure UV p95 porte sur les échantillons retrouvés. Les rapports donnent aussi l’aire du candidat par cause de rejet, les cellules d’atlas couvertes, les inversions, le déplacement physique du décor et les couples de points retrouvés de part et d’autre des coutures. Le pourcentage de triangles transférés du lot 017 utilise un autre dénominateur.

| Étape | Surface utilisable GT / Berline | Erreur UV p95 GT / Berline | Paires de couture retrouvées GT / Berline |
|---|---:|---:|---|
| A · même géométrie, diagonales changées et subdivision | 99,67 % / 99,98 % | < 0,001 / < 0,001 px | 1 208 / 1 211 · 2 510 / 2 595 |
| B · retopologie avec écarts jusqu’à 0,6 mm | 99,47 % / 99,80 % | 0,11 / 0,10 px | 1 157 / 1 211 · 2 345 / 2 595 |
| C · déformation contrôlée de quelques millimètres | 97,74 % / 98,39 % | 0,74 / 0,67 px | 760 / 1 211 · 1 739 / 2 595 |
| D · TRELLIS, une image | 5,35 % / 24,92 % | 1,21 / 0,75 px | 10 / 1 211 · 169 / 2 595 |
| D · TRELLIS, trois images | 9,15 % / 6,61 % | 0,89 / 1,08 px | 43 / 1 211 · 18 / 2 595 |

Les seuils minimaux de couverture des étapes A, B et C sont respectivement de 98 %, 97 % et 94 %, avec p95 UV ≤ 2 px et une aire inversée inférieure ou égale à un millionième de la référence. Chaque étape franchit ses seuils avant l’exécution de la suivante. L’étape C laisse des coupures à certaines coutures malgré sa couverture surfacique élevée. Au meilleur résultat D, le décor reste à environ 11,1 mm de sa position physique p95 et 169 des 2 595 paires de couture sont retrouvées. La confirmation multivue ramène la couverture du meilleur résultat D à 24,67 %. Aucun essai supplémentaire de génération n’a été nécessaire.

Le dossier `E:\OpenDarkLivery\Development\qualification\ODL-3D-UV-TRANSFER-018` contient les JSON et les comparatifs UV. Les vues utilisent la même caméra pour la référence et le transfert. Le quadrillage d’atlas, les bandes définies en 3D qui traversent plusieurs panneaux, le logo asymétrique, les cercles, les textes et le numéro 37 proviennent d’une même mire. La méthode est reproductible avec `ODL_UV_TRANSFER_LAB` pointant sur `artifacts/hybrid017-lab`, `ODL_UV_TRANSFER_OUTPUT` sur le dossier E: ci-dessus et `ODL_UV_TRANSFER_STAGE` réglé successivement à A, B, C puis D. Le filtre de test est `QualifyAuthorizedVehicleStage018`.

À la livraison initiale, la Release Windows a compilé sans avertissement. Les dix contrôles ciblés comprenaient la vérification des coutures, les exports GLB et OBJ et l’adaptation UV dans le Studio Windows natif. Le SHA-256 du binaire initial est `329ac033ce29a305f0f5aa9540efebeea2dd6f8b20b287a82a2087c8cd999594`.

## Clôture et contrôle des raccords

Une face rejetée peut maintenant être contrôlée à l’aide d’une arête de référence partagée exactement par deux faces d’îlots différents. Les deux sommets candidats doivent correspondre sans ambiguïté aux extrémités de cette arête. Le recalage déplace les points de contrôle de la projection et vérifie leur distance dans le repère d’origine. Les coordonnées de coin suivent la même projection que celles des faces déjà vérifiées dans l’îlot. La géométrie et les faces déjà vérifiées gardent leurs coordonnées. Les découpes utilisent un même plan de projection pour les deux côtés du raccord et contrôlent l’écart géométrique sur la région effectivement couverte. Les seuils de distance, de normales et d’erreur UV de la recette initiale restent ceux du lot 018.

| Étape | Paires retrouvées GT, initial → clôture | Paires retrouvées berline, initial → clôture | Surface utilisable à la clôture GT / berline |
|---|---:|---:|---:|
| A | 1 208 → 1 209 sur 1 211 | 2 510 → 2 510 sur 2 595 | 99,67 % / 99,98 % |
| B | 1 157 → 1 174 sur 1 211 | 2 345 → 2 424 sur 2 595 | 99,48 % / 99,83 % |
| C | 760 → 1 029 sur 1 211 | 1 739 → 2 061 sur 2 595 | 98,04 % / 98,56 % |

En C, l’erreur UV p95 est de 0,73 px et 0,67 px sur 1 024. L’écart de raccord p95, calculé sur l’ensemble plus large des paires retrouvées, passe de 1,78 à 2,07 mm sur la GT et de 1,25 à 1,53 mm sur la berline. Le meilleur des quatre GLB TRELLIS réutilisés atteint 24,95 % de surface utilisable. Le verdict D reste insuffisant pour une livrée complète. Le dossier `E:\OpenDarkLivery\Development\qualification\ODL-3D-UV-TRANSFER-018\cloture` contient les JSON, les mires et les planches de clôture. Les mesures initiales restent au niveau supérieur.

La Release Windows de clôture a compilé sans avertissement. Les onze contrôles ciblés, la recette Windows native incluse, et les vérifications B à D ont réussi. L’installation de référence sur E: a été mise à jour en place. Le SHA-256 de l’assembly installé et testé est `ae9e428f39b9c104f1491aee3beb49568cd581ea9bbbba68a59e4bb522306d91`. Le laboratoire IA et le SBOM d’origine s’appliquent aux mêmes GLB d’essai.

## Composants AutoMesh

Le banc affine les vitrages latéraux et arrière et reconstruit les optiques, les miroirs extérieurs, le pneumatique et la jante avant gauche à partir de contours calibrés. Il compare les silhouettes en vues réservées, les intersections avec la peinture, le bord du vitrage et l’écart de surface p95 dans les deux sens sur l’actif autorisé. Le filtre `QualifyAdditionalNativeParts018` avec `ODL_COMPONENT_REVIEW_018=1` produit les GLB de pièces et les rapports sous `composants`.

Le pare-brise 016 est conservé. La vitre gauche GT du 017 est conservée aussi. Sa variante passe de 92,10 % à 93,30 % d’IoU mais l’écart géométrique symétrique p95 remonte de 9,68 à 9,89 mm. La jante avant gauche de la berline atteint 94,40 % et un écart p95 de 19,88 mm en pièce isolée. Le pneumatique correspondant échoue au contrôle de forme, malgré un meilleur contour. L’intégration du couple pneu-jante et ses raccords restent à qualifier. Les optiques avant de la berline progressent de 81,07 % à 91,67 % et de 26,51 à 13,35 mm p95, avec trois triangles qui traversent encore la peinture. Les autres vitrages et pièces essayées échouent aux contrôles de silhouette, de surface ou de contact. L’aileron, le splitter, le diffuseur et les pare-chocs restent en attente de contours indépendants attribués à chaque pièce. Les assemblages de référence 016 et 017 sont conservés.

[Demandes d’autorisation soumises à validation](ODL-3D-UV-TRANSFER-018-PROVIDERS.md) · [Registre des licences](ODL-3D-UV-TRANSFER-018-LICENSES.md) · [SBOM différentiel](ODL-3D-UV-TRANSFER-018.cdx.json) · [Validation de la Release x64](ODL-GIT-CONSOLIDATION-004.md)
