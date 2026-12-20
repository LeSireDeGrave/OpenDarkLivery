# ODL-UV-PANELS-003 · Atlas indépendants par panneaux

Dans le Studio 3D, ouvrez la fiche du modèle puis **Générer un atlas UV indépendant…**. Choisissez les matériaux de carrosserie, le côté de l’atlas et le sens de l’avant. L’orientation automatique suit l’axe horizontal le plus long dans son sens positif. Le fichier dérivé ajoute un canal UV et conserve les canaux importés. La projection et le gabarit officiels LibreCorsa restent réservés au projet simulateur.

Le générateur tient compte de la continuité des arêtes, des normales, des objets et des matériaux. Il distingue les noms déduits des libellés du modèle, les régions estimées par leur géométrie et les corrections confirmées par l’utilisateur. Le guide affiche des repères colorés sur les plus grands îlots. Dans **Sélection 3D**, la liste des panneaux indique l’origine de chaque libellé. La sélection croisée regroupe les îlots d’un même panneau lorsque l’on clique dans le gabarit ou sur la voiture.

Avant le dépliage, **Corriger les panneaux et coutures…** permet de cliquer une région en 3D, de lui donner un nom ou de la séparer par un plan X, Y ou Z passant par le point choisi. La séparation suit les triangles existants. Sur un projet déjà peint, la liste **Sélection 3D** permet de confirmer un nom sans déplacer les UV ni les décors. Le guide incorporé garde les libellés imprimés au moment de sa génération.

## Comparaison à 2 048 px

| Modèle et matériaux testés | Îlots xatlas 002 → 003 | Aire géométrique unique dépliée | Aire d’atlas occupée 002 → 003 | Anisotropie de déformation P95 002 → 003 |
|---|---:|---:|---:|---:|
| Porsche 963 LMDh · trois matériaux de peinture | 1 084 → 1 001 | ≈ 100 % | 53,99 % → 50,90 % | 1,046 → 1,036 |
| Ferrari 458 Italia · `Body_Color` | 350 → 277 | 100 % | 45,79 % → 46,29 % | 1,022 → 1,020 |
| Tesla Model 3 Highland · quatre matériaux de capot et portes | 1 037 → 986 | 99,98 % | 40,79 % → 41,08 % | 1,062 → 1,063 |

L’aire géométrique est calculée sur la sélection de matériaux, après regroupement des triangles coïncidents. Sur la Ferrari, les 40 277 triangles dépliés représentent environ 50 % de l’aire brute si l’on additionne aussi les 40 289 triangles coïncidents. Ceux qui possèdent un représentant déplié sont écartés du rendu dans ce canal indépendant, afin que la peinture reste visible. La géométrie d’origine reste disponible dans le fichier et dans ses canaux source.

Les contrôles ne trouvent aucun chevauchement ni inversion parmi les faces dépliées. Sur la Tesla, 34 triangles représentant environ 0,017 % de l’aire unique restent hors de l’atlas après le contrôle de chevauchement.

| Modèle | Arêtes de couture 002 → 003 | Rapport P95 des longueurs UV de part et d’autre d’une couture | Marge minimale échantillonnée |
|---|---:|---:|---:|
| Porsche 963 LMDh | 3 410 → 3 208 | 1,24 → 1,20 | 0 → 0 texel |
| Ferrari 458 Italia | 3 806 → 3 492 | 1,46 → 1,38 | 5 → 5 texels |
| Tesla Model 3 Highland | 5 847 → 5 720 | 1,33 → 1,31 | 5 → 5 texels |

La marge est mesurée par rastérisation à 2 048 px sur quatre directions. Sur la Porsche, des îlots calculés par ODL se touchent localement par pixels voisins, sans recouvrement mesuré.

Les formats 1 024, 2 048, 4 096 et 8 192 px sont contrôlés sur la Porsche. La résolution est également saisissable. La capacité du tampon et la mémoire disponible déterminent les dimensions calculables.

La sélection croisée, la peinture raster, la décoration vectorielle, le numéro 27 et la sauvegarde suivie de réouverture sont contrôlés sur les trois voitures. La bande traverse deux îlots sur la Porsche et la Ferrari, sans avertissement. Sur la Tesla elle traverse cinq îlots entre la porte gauche et le capot. Ce dernier raccord utilise la validation manuelle, car ces surfaces ne partagent pas une arête 3D unique.

Sur le Bureau 2, l’installation de référence E: affiche les trois projets dans l’atelier mixte et dans le showroom avec la RTX 5070. Le showroom Porsche est également passé par le moteur CPU. Le projet officiel LC-LMDH a été rouvert en atelier mixte et le test ciblé confirme ses coordonnées et protections de projection GPU.

La recette locale comprend les fichiers V6 éditables, les guides avant/après, les captures natives et les mesures détaillées. Les trois actifs CC BY 4.0 sont attribués dans le dossier local de qualification. Le module natif conserve sa notice MIT xatlas. Le rangement des îlots applique une rotation qui conserve leur sens et la lecture des motifs. [Provenance des modèles](ODL-MODEL-FINDER-MODELES-REELS.md) · [Notices des composants](THIRD_PARTY_NOTICES.md)
