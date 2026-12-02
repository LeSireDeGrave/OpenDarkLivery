# ODL-3D-AUTONOMIE-009

## Reconstruction par panneaux UV

Dans **Reconstruire le véhicule en 3D**, importer le calque filaire du PSD, du XCF ou du PNG et sélectionner **009 · Panneaux UV sous contraintes**. La trace conserve les sommets, arêtes et intersections à l’échelle du template. La triangulation plane est subdivisée suivant le pas de la mire UV. Les sous-triangles voisins partagent leurs sommets sur une même arête. Les coordonnées UV d’origine restent dans leur repère.

Les panneaux sont déformés à partir des points triangulés dans des vues calibrées et de l’échelle donnée par l’empattement documenté. Un ajustement affine local donne la première position. Une courbure quadratique régularisée est retenue là où elle améliore les erreurs sur des points réservés et reste dans le voisinage des mesures. Les bords de panneaux peuvent rejoindre un sommet mesuré proche lorsque la géométrie, les normales et la séparation dans l’atlas concordent. Les normales sont recalculées. Les contrôles éliminent les intersections détectées, les doublons proches et les triangles qui masquent des points peints vérifiés. Le filtrage peut conserver une portion d’un panneau même si son contour entier manque de mesures.

Le GLB distingue les observations UV triangulées des panneaux dont la profondeur est interpolée. Les rapports donnent le nombre de régions entières et partielles, les sommets de couture ancrés, les rejets et les zones sans ancrages suffisants. Le SVG vectorisé, le GLB à plat et le GLB en 3D sont livrés séparément. 009 n’utilise aucun moteur d’inférence. Tous les modes précédents restent disponibles.

La déformation laplacienne et ARAP étudiées utilisent des contraintes de poignée et une géométrie de référence. Sur ce filaire, le passage du plan UV à une carrosserie courbe a besoin de mesures qui fixent le sens des normales et l’échelle. Le solveur 009 utilise ces ancrages pour l’ajustement local et réserve des observations pour décider si la courbure améliore le modèle affine. Le code est natif C#. [Déformation laplacienne, ETH Zurich](https://igl.ethz.ch/projects/Laplacian-mesh-processing/Laplacian-mesh-editing/), [ARAP et licence MPL-2.0 de libigl](https://libigl.github.io/libigl/tutorial/)

## Comparaison contrôlée

Les trois séries indépendantes autorisées reprennent les caméras et les quatre vues de contrôle de 007 et 008. Ces vues ne servent pas à la déformation. Les géométries originales servent aux mesures de vérité. Les filaires raster du banc proviennent des atlas des références. Les fichiers de ce banc mesurent l’algorithme sur des références automobiles et restent distincts des gabarits de simulateur.

Les triplets de chiffres de distance et les rapports détaillés sont dans les JSON. Le tableau donne la couverture à 10 mm selon les méthodes **005 / 007 / 008 avec Depth Anything / 009**. La géométrie extérieure agrège les surfaces extérieures visibles avec et sans UV de peinture, pondérées par leur aire de référence.

| Véhicule | Géométrie extérieure à 10 mm | Surfaces peinturables à 10 mm | Gain peinturable 009 face à 007 |
| --- | ---: | ---: | ---: |
| Boxy Off-Roader | 60,17 / 60,81 / 60,92 / 37,96 % | 94,64 / 94,93 / 94,93 / 97,90 % | +2,98 points |
| Executive Sedan | 76,05 / 76,52 / 76,64 / 54,26 % | 98,79 / 98,92 / 98,92 / 99,66 % | +0,74 point |
| GT Race Car | 68,28 / 67,46 / 67,50 / 48,51 % | 99,05 / 99,24 / 99,24 / 99,57 % | +0,33 point |

| Véhicule | IoU des silhouettes 007 → 009 | RMS des motifs 007 → 009 | Cellules UV visibles 007 → 009 | Cellules UV occultées par les compléments 007 → 009 | Arêtes ouvertes 007 → 009 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Boxy Off-Roader | 97,70 → 57,22 % | 0,586 → 0,659 px | 23 693 → 27 659 | 3 456 → 70 | 43 944 → 17 108 |
| Executive Sedan | 99,01 → 73,29 % | 0,444 → 0,446 px | 43 188 → 43 513 | 516 → 39 | 16 733 → 11 364 |
| GT Race Car | 98,63 → 68,58 % | 0,375 → 0,381 px | 57 240 → 58 492 | 1 353 → 79 | 18 638 → 11 133 |

Les cellules sont comptées sur les quatre vues indépendantes. Les panneaux 009 sont classés comme compléments lors de la mesure de l’occultation. La comparaison vérifie que chaque triangle mesuré garde ses positions et ses UV. Les trois résultats ont zéro arête non-manifold. Les arêtes ouvertes ne mesurent pas la complétude, car la géométrie non peinte est moins étendue en 009. La vue Studio de la GT montre des manques dans le vitrage, les roues et le bas de caisse. Le mode 009 est disponible pour le travail des surfaces peintes, avec 007 comme choix initial pour un aperçu automobile plus complet.

## Bibliothèque automobile et UV Match

**Model Finder · véhicule du simulateur** affiche les sources officielles et les pistes d’actifs pour les identifiants techniques correspondants. Une fiche catalogue, une licence déclarée ou une ressemblance ne valident pas la compatibilité. Le téléchargement par URL directe et l’import local restent disponibles. Sketchfab est facultatif.

**Importer un modèle et sa recette UV** vérifie l’empreinte du glTF et de ses dépendances, celle du guide et ses dimensions ainsi que l’identité du véhicule dans la recette. Le mode restitué exige un repère de contrôle indépendant pour chaque îlot. UV Match indique les inversions, la distorsion, les écarts de couture, le recouvrement et les écarts aux repères. La mire asymétrique code les lignes et colonnes pour le contrôle visuel des orientations. La validation associe au modèle la licence fournie et la recette contrôlée. La bibliothèque restaure le paquet par son empreinte et ne redemande pas ces opérations à la prochaine livrée sur le même atlas.

| Simulateur et véhicule repéré | État des ressources et de la qualification |
| --- | --- |
| Le Mans Ultimate · Porsche 911 RSR-19 | Le PSD officiel est présent. La fiche de la RSR GTE 2020 affiche CC BY. Il reste à établir la provenance du maillage, la concordance avec le millésime voulu et le calage sur le PSD. La reconstruction depuis le showroom LMU reste suspendue à l’autorisation. [Documentation LMU](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate), [candidat](https://sketchfab.com/3d-models/porsche-911-rsr-gte-2020-8ed2267ab5a745f695e4ea9bf0272712), [données Porsche](https://newsroom.porsche.com/dam/jcr%3Acb514a9c-0ecb-4f43-86f3-9724cf2d2738/PI20190706e_The%20new%20911%20RSR.pdf) |
| Automobilista 2 · Mercedes-AMG GT3 Evo | Le gabarit Reiza et un parcours DDS existent. La fiche CC BY crédite une source antérieure. Il reste à établir l’origine du maillage et à vérifier le mapping. [Guide Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/), [fiche du modèle](https://sketchfab.com/3d-models/mercedes-amg-gt3-evo-2020-wwwvecarzcom-39e77243109f4e5cb7134b6f31c8f619) |
| Assetto Corsa EVO · Mazda MX-5 NA (1994) | La Mazda NA de Lexyc16 porte une licence CC BY. La génération correspond, et le millésime exact, les dimensions et le calage sur le guide d’EVO restent à établir. Le SDK couvre la création de véhicules autorisés. [Catalogue Kunos](https://assettocorsa.gg/assetto-corsa-evo/), [modèle Lexyc16](https://sketchfab.com/3d-models/mazda-miata-mx-5-na-d51fcd44b74f4daf8012c41e0400c041), [licence du SDK](https://store.steampowered.com/eula/4813350_eula_0) |
| Assetto Corsa Rally · Peugeot 306 Maxi Kit Car | Le template officiel Body est présent dans l’installation Steam. Aucun maillage exploitable de la variante exacte avec droits d’adaptation établis. La présence du template permet la recette de livrée DDS présentée ci-dessous. [Déclaration d’ajout du véhicule](https://support.505games.com/hc/en/assetto-corsa-rally/articles/assetto-corsa-rally-0-4-update-steam-3), [guide des templates](https://support.505games.com/hc/en/assetto-corsa-rally/articles/assetto-corsa-rally-0-6-update-steam-6) |
| iRacing · Global Mazda MX-5 Cup | Le modèle commercial 2016 correspond à la variante Cup annoncée. Il reste à qualifier la géométrie pour la version actuelle et à obtenir des droits compatibles avec l’usage d’un actif local récupérable. [Voiture iRacing](https://www.iracing.com/cars/global-mazda-mx-5-cup/), [fiche du modèle](https://www.cgtrader.com/3d-models/car/racing-car/mazda-mx-5-2016-cup-race-car), [conditions du fournisseur](https://www.cgtrader.com/pages/terms-and-conditions) |

### Recette Peugeot 306 Maxi

ODL a ouvert le gabarit Body 4 096 × 4 096 fourni avec le jeu, peint une livrée d’essai dans l’atelier UV, rouvert le projet ODL et produit le paquet DDS BC3. L’installation a été exécutée dans un dossier de qualification séparé et les fichiers installés ont été vérifiés. L’empreinte SHA‑256 du gabarit Steam est restée `310D9F56E194AD1AD63F4257619229878A6150205659956A818AB08651063355`. Le manque de modèle 3D de la bonne variante avec droits vérifiables bloque l’adaptation UV à la voiture, la peinture directe dans le Studio et la comparaison dans le jeu. Aucun actif de substitution n’a été utilisé pour cette recette.

## Studio 3D

La sculpture **Aplanir** ramène progressivement les sommets modifiables vers le plan tangent de la face au point du pinceau. Le parcours du pinceau suit les arêtes de la surface. Les UV et les sommets des faces mesurées restent inchangés. Le graphe PBR ajoute **Niveaux du masque** pour remapper un même signal vers la rugosité, le vernis ou les autres sorties accessibles. La finition vitrage adapte son opacité à l’angle de vue sur CPU et GPU. La structure de sculpture et le graphe s’appuient sur les concepts de brosse et de canaux étudiés dans ArmorPaint. [Manuel ArmorPaint](https://github.com/armory3d/armorpaint_web/blob/main/manual.md), [licence du code](https://github.com/armory3d/armorpaint/blob/main/license.md)

La recette Windows a validé le pinceau, l’aérographe, le dégradé et la gomme sur la RTX 5070, avec des mises à jour partielles de la texture et une réouverture ODL. La génération des panneaux et le graphe natif fonctionnent sur CPU.

## Livraison Windows

L’exécutable est dans `E:/OpenDarkLivery/Development/desktop-runtime/release-odl-3d-autonomie-009`. Les preuves se trouvent dans `E:/OpenDarkLivery/Development/qualification/ODL-3D-AUTONOMIE-009`, avec les projets texturés et mesures par voiture, la recette Peugeot officielle et les contrôles du Studio. Le dossier `tools` de la Release pointe vers les composants facultatifs déjà installés avec 008 pour éviter une deuxième copie. Windows est la plateforme qualifiée pour cette livraison.
