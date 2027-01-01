# ODL-LIBRECORSA-001

## Résultat de la recette

Recette Windows sur le Bureau 2 de `PC-GAMING`, depuis ODL `55af58d3034bf9df1f59170efc3be29d5172484a`. Le projet « 963 Nuit Boréale » est éditable au format ODL V6. Le paquet `odl.lc-lmdh-nuit-boreale` contient `mod.json`, `ATTRIBUTION.txt` et `skins/nuit-boreale/atlas.png`, en 2048 × 2048. La fonction officielle `checkPackage` à la révision `0497b3c38d94a569b322bd4ec681db4a42922cac` l’accepte. Le ZIP reproduit exactement les trois fichiers contrôlés. Les preuves locales sont dans `artifacts/librecorsa-001/`.

LibreCorsa Desktop est absent des installations trouvées. La recette couvre l’atlas rendu par ODL, le format du paquet et l’aperçu comparatif fondé sur la projection officielle. L’étape de chargement dans le garage et la comparaison dans le simulateur restent à valider. Les cinq adaptateurs d’ODL restent les adaptateurs opérationnels.

Le dossier de livraison contient `963-Nuit-Boreale-LC-LMDH.odl`, `963-Nuit-Boreale-LibreCorsa.zip`, `validation-officielle.json` et les captures natives numérotées. L’atlas exporté a pour SHA-256 `e21b80f4e06ae5f08397a2086945fbba4d72093047ba49ae425dd2ffd186078e`. Le projet séparé `Projection-LC-LMDH-Apercu-ODL.odl` contient le maillage d’aperçu et le résultat précalculé.

Après édition et sauvegarde de la livrée dans ODL, `artifacts/librecorsa-001/Exporter-Livree.ps1` ouvre le projet enregistré, rend son atlas et reconstruit le paquet et les captures. Le script contrôle que l’export conserve le fichier ODL source.

## Provenance et projection LC-LMDH

Le GLB LC-LMDH public de LibreCorsa provient de la **Porsche 963 LMDh Hypercar** de kilianhoffmann13, CC BY 4.0. LibreCorsa a retiré l’ancienne livrée et simplifié le maillage, séparé les roues et le volant et calé l’empattement à 3,148 m. Le fichier public est celui mesuré au lot Model Finder, SHA-256 `c755092796b7308f6d6dfd7ff112d985237baacf45765a7081722e90b596091d`. La décompression meshopt fournit la copie de travail sans redépliage. Le gabarit d’origine mesure 2048 × 2048, SHA-256 `67e1fb9d6cabf2cefed553e3c55013b3634bade425cc8cea6caf573b77e472f0`. [Crédits](https://github.com/librecorsa/librecorsa/blob/0497b3c38d94a569b322bd4ec681db4a42922cac/CREDITS.md) · [Gabarit](https://github.com/librecorsa/librecorsa/blob/0497b3c38d94a569b322bd4ec681db4a42922cac/docs/livery-templates/lc-lmdh/lc-lmdh-template.png)

| Vue | Rectangle dans l’image, origine en haut à gauche | Orientation de l’image |
|---|---|---|
| Dessus | x 0, y 0, 2048 × 832 | Avant à droite. Gauche de la voiture en haut. |
| Profil gauche | x 0, y 832, 2048 × 448 | Avant à gauche. |
| Profil droit | x 0, y 1280, 2048 × 448 | Avant à droite. |
| Arrière | x 0, y 1728, 1024 × 320 | Vue depuis l’arrière. |
| Avant | x 1024, y 1728, 1024 × 320 | Vue depuis l’avant. |

LibreCorsa mélange les échantillons des vues selon la normale de la surface. Les zones de transition dépendent du profil LC-LMDH et d’un retrait de deux pixels dans les rectangles. Les vitres, grilles et ouvertures sont exclues par le modèle et la sélection des matériaux. Une même projection peut atteindre plusieurs pièces en profondeur. Le guide cite notamment l’aileron et le pont arrière, ainsi que la dérive et le passage de roue arrière. Les logos et numéros sur les faces obliques peuvent s’étirer ou se répéter. [Guide des livrées](https://github.com/librecorsa/librecorsa/blob/0497b3c38d94a569b322bd4ec681db4a42922cac/docs/LIVERIES.md) · [Projection de référence](https://github.com/librecorsa/librecorsa/blob/0497b3c38d94a569b322bd4ec681db4a42922cac/src/lib/render/livery-projection.ts)

Dans le projet ODL de livraison, le gabarit est un calque technique verrouillé. Les aplats, les bandes, le logo asymétrique et les numéros sont vectoriels. Le motif de points est un calque raster. Le PNG exporté contient la livrée seule. Pour l’aperçu, le calculateur LibreCorsa d’origine a été exécuté séparément et ses échantillons précalculés dans un atlas de travail, puis affichés par le Showroom natif d’ODL. Cet aperçu se régénère après modification du PNG. Les captures n’incluent pas le rendu du garage, les variations de finition ni le traitement de face arrière du shader en temps réel.

Les témoins colorés de la bande longitudinale sont présents sur des composants distincts du nez, du pavillon et de l’ensemble arrière. La bande transversale atteint le pavillon, les parties latérales du cockpit et les flancs. La vérification sépare les composants par arêtes géométriquement communes et conserve les matériaux. Les deux couleurs sont retrouvées sur 18 composants au total au seuil de comptage de la recette. Les vues avant et arrière sont conservées avec le détail des composantes dans `reference-projection.json`. La couverture visible se termine aux ouvertures ou aux pièces protégées. Le calage perceptif dans le simulateur reste à vérifier.

## Générateur d’atlas indépendant

[Scripts/generate_vehicle_uv_atlas.py](../Scripts/generate_vehicle_uv_atlas.py) s’exécute avec le Python et xatlas 0.0.11 existants. Le programme prend un GLB autonome décompressé, les noms des matériaux à peindre et une résolution. Il préserve les positions, normales, matériaux, nœuds et canaux UV d’origine. Un canal indépendant est écrit dans un nouveau fichier. Les coutures peuvent dupliquer les sommets nécessaires, avec les mêmes attributs aux coins d’origine. Le soudage à 1 µm sert exclusivement au calcul des cartes. Les triangles dégénérés ou géométriquement superposés à l’identique dans une même primitive restent dans le maillage et sont exclus du dépliage. Les orientations sont celles du paramétrage local xatlas, sans rotation de rangement supplémentaire. Les suggestions de régions reposent sur les positions et les normales dans le repère du modèle. La segmentation physique des panneaux et l’organisation visuelle complète restent à établir.

Exemple en PowerShell avec le Python qui fournit NumPy et xatlas dans le laboratoire existant.

```powershell
& $odlAtlasPython Scripts/generate_vehicle_uv_atlas.py source.glb sortie.glb --resolution 2048 --padding 8 --material paint_primary --material paint_accent --material paint_secondary
```

Le rapport JSON indique la résolution cible, le rectangle de rangement xatlas, la marge effective après mise au carré, les îlots, la densité et l’anisotropie. Le contrôle secondaire a comparé chaque attribut aux coins des triangles d’origine et rasterisé l’intérieur des triangles UV sur chaque résolution ci-dessous. Le nombre de texels superposés est une mesure discrète à la résolution de test. L’analyse géométrique native d’ODL peut aussi signaler des superpositions sous-pixel.

| Source et périmètre | Îlots xatlas | Faces UV utilisables dans la mesure | Texels superposés à 2048 | Anisotropie P95 |
|---|---:|---:|---:|---:|
| Porsche 963, trois matériaux de peinture LibreCorsa | 1 074 | 13 293 sur 13 558 | 1 | 1,17 à 1,29 |
| Ferrari 458 Italia, `Body_Color` | 324 | 40 277 sur 80 566 | 0 | 1,07 |
| Tesla Model 3 Highland, quatre matériaux de capot et portes sélectionnés | 980 | 35 976 sur 35 976 | 162 | 1,07 à 1,16 |

Pour la Porsche, xatlas compte 837 cartes sur le matériau principal. L’analyse native ODL y compte 852 îlots actifs, contre 2 149 pour le dépliage précédent. Il faut donc conserver une différence de définition entre carte xatlas et îlot ODL. La Ferrari n’avait aucun UV non dégénéré sur sa carrosserie principale. La Tesla avait ses UV de capot hors de la tuile 0–1. La Ferrari conserve de nombreux triangles géométriquement coïncidents dans la source et ODL signale encore des superpositions sous-pixel. La Tesla conserve des superpositions à la résolution de travail. Aucun atlas de ces deux variantes ne reçoit une qualification de livrée couvrant l’ensemble du véhicule.

| Porsche 963, résolution | Marge mesurée | Texels superposés |
|---|---:|---:|
| 1024 | 4,98 px | 0 |
| 2048 | 6,10 px | 1 |
| 4096 | 6,63 px | 5 |
| 8192 | 6,74 px | 25 |

Les trois GLB de 2048 px sont réouverts dans ODL et leurs captures mêlent carte et géométrie. Le nouvel atlas Porsche a aussi servi à tester le pinceau et la pose vectorielle directement sur la voiture. La bande dans cet atlas passe deux coutures sur deux îlots du matériau principal avec le mode de projection visuelle. Ce contrôle UV est distinct du contrôle de la livrée LibreCorsa sur plusieurs composants géométriques.

La suite ciblée Windows x64 du nouvel atlas, de la continuité et d’UV Match passe dix tests. Les deux étapes du script réutilisable ouvrent ensuite le projet existant et affichent l’aperçu. Elles valident le paquet avec le contrôle officiel et conservent le SHA-256 du projet source.

## Bibliothèque et licences

- **LC26**, concept F1 2026 conçu par Qvist Designs, CC BY 4.0. LibreCorsa a adapté l’échelle et la géométrie. Son volant provient du modèle AM26 de DeX, CC BY 4.0. Deux gabarits propres au LC26 ont été vérifiés en 2048 × 2048, un par vues et un déplié. [Crédits](https://github.com/librecorsa/librecorsa/blob/0497b3c38d94a569b322bd4ec681db4a42922cac/CREDITS.md) · [Gabarits LC26](https://github.com/librecorsa/librecorsa/tree/0497b3c38d94a569b322bd4ec681db4a42922cac/docs/livery-templates/lc26)
- **LC25**, concept original de shunqi, CC BY 4.0. Sa livrée s’inspire de la McLaren MCL39. LibreCorsa l’a adapté, dont les matériaux et les roues, et utilise également le volant AM26 de DeX. Les gabarits par vues et déplié du LC25 ont chacun été vérifiés en 2048 × 2048. [Auteur](https://api.sketchfab.com/v3/models/c6194270002b401bb25be7e35ab56e34) · [Gabarits LC25](https://github.com/librecorsa/librecorsa/tree/0497b3c38d94a569b322bd4ec681db4a42922cac/docs/livery-templates/lc25)
- Le calcul de référence et la vérification ont exécuté les modules LibreCorsa **AGPL-3.0-or-later** d’origine depuis leur dossier de recette avec leur licence et leur révision. Le lot n’intègre pas ces sources dans le code ou le produit ODL. Les scripts ODL gardent **GPL-3.0-or-later**. xatlas et ses liaisons Python sont utilisés sous MIT. Les modèles et gabarits restent sous leurs licences propres, et leur attribution est jointe aux preuves. La livrée originale porte son propre crédit CC BY 4.0 dans le paquet. [Politique ODL](POLITIQUE-LICENCES.md) · [AGPL de LibreCorsa](https://github.com/librecorsa/librecorsa/blob/0497b3c38d94a569b322bd4ec681db4a42922cac/LICENSE) · [Licence xatlas](https://github.com/jpcy/xatlas/blob/master/LICENSE)
