# ODL-PERFORMANCE-CLONES-001 · Atelier 2D

## Banc du 15 décembre 2026

Référence source `203442ae1ed5c79c156b7d0dffa086009e76736f`. La comparaison part des 102 fichiers de la Release canonique 2D `1.0.0-stabilisation001` sur E, vérifiés avec le manifeste de stabilisation. La candidate locale garde le numéro fonctionnel et porte la révision `203442a.local` (préfixe), MVID `23fa0fc1ff304bc581beb801b41022cb`. Les 97 fichiers communs sont identiques. Les cinq changements concernent l'exécutable, sa DLL et trois bibliothèques recompilées avec la nouvelle identité. Aucun changement de dépendance, de format, de palette, de résolution ou de simulateur.

Windows x64, Ryzen 7 7800X3D, 31,06 Gio de mémoire physique, RTX 5070 (pilote 32.0.16.2147), Radeon intégrée et moniteurs virtuels présents. Windows indique 164 Hz. SDK .NET 10.0.400, Release, Avalonia Windows et Skia. Le banc VSTest appelle le démarrage natif de l'application et ouvre la vraie fenêtre de 1 550 × 1 000 DIP. Les compteurs du processus comprennent l'hôte de test. Chaque palier dispose d'un nouveau processus et d'un profil distinct. Les autres applications du poste et les caches disque de Windows restent en place.

Le maître associe un raster RGBA de 256 × 256, un texte et un triangle sur une page de 480 × 320. Les copies suivent un guide vertical, chacune avec son placement propre. Chaque mouvement de 0,4 mm alterne le sens. Le banc contrôle l'identité des pixels de chaque projection et l'unicité de la ressource V6. La première modification après affichage constitue la mesure à froid. Les 100 suivantes donnent les percentiles au rang supérieur des intervalles entre rappels d'animation Avalonia. Ces intervalles incluent les vérifications et la traversée des visuels. Ils ne mesurent pas la présentation physique de l'écran. Les temps d'archive couvrent capture et écriture, puis lecture, reconstruction et contrôle des clones, deux fois sur le même chemin.

La charge CPU est le temps du processus rapporté au temps mural et au nombre de processeurs logiques. La série principale relève la VRAM et le maximum des compteurs de moteurs GPU du PID pendant une poursuite du mouvement hors chronométrage. C'est un échantillon, sans attribution à une carte précise. Les compteurs natifs comprennent les handles, GDI et USER. Le tas managé, son volume engagé et la mémoire privée sont des grandeurs distinctes. Les allocations cumulées sur 100 mouvements incluent tous les threads. Les sous-totaux propagation et redessin portent sur le thread UI.

## Comparaison de la référence et de la candidate

Chaque cellule va de la référence vers la candidate. La mémoire est en Mio, les temps en ms. Les [14 relevés détaillés](ODL-PERFORMANCE-CLONES-001-mesures.csv) comprennent aussi la première modification, les allocations, les compteurs natifs et GPU, les archives et les empreintes des textures. Windows 11 Professionnel 10.0.26300. Ordre des paires 128, 1, 0, 16, 32, 64, 256, référence en premier.

| Clones | Privée | Résidente | Alloués sur 100 mouvements | P50 | P95 | P99 |
|---:|---:|---:|---:|---:|---:|---:|
| 0 | 395 → 391 | 293 → 292 | 35 → 33 | 6,06 → 6,06 | 6,63 → 6,66 | 12,22 → 9,09 |
| 1 | 406 → 399 | 306 → 301 | 48 → 40 | 6,06 → 6,06 | 6,62 → 6,28 | 18,54 → 8,04 |
| 16 | 440 → 400 | 344 → 298 | 247 → 133 | 14,18 → 7,45 | 22,91 → 10,29 | 49,34 → 27,28 |
| 32 | 486 → 425 | 398 → 324 | 442 → 236 | 11,02 → 11,31 | 24,86 → 20,08 | 55,24 → 41,57 |
| 64 | 658 → 424 | 561 → 334 | 832 → 419 | 10,19 → 8,63 | 26,36 → 16,59 | 35,90 → 30,57 |
| 128 | 1293 → 457 | 1204 → 367 | 1616 → 793 | 17,47 → 12,42 | 38,90 → 23,54 | 42,67 → 26,75 |
| 256 | 3883 → 486 | 3807 → 399 | 3212 → 1560 | 69,01 → 16,91 | 110,49 → 37,00 | 119,84 → 49,41 |

À 128 clones, le P95 baisse de 39,5 % et la mémoire privée de 64,7 %. L'intervalle médian de 12,42 ms est compatible avec 60 images/s. Le P95 dépasse encore les 16,67 ms nécessaires pour tenir ce rythme sur 95 % des observations. La cible de 33,33 ms est atteinte à 128, pas à 256. Le P95 de redessin à 128 passe de 31,92 à 18,82 ms. À 256, le maître modifié impose encore 25 600 reconstructions de projections sur 100 pas. La prochaine piste consiste à représenter les translations rigides par une matrice commune, avec vérification des pivots, des masques et des positions locales avant réutilisation.

**Réserve sur la propagation.** À 128 clones, la médiane de la phase isolée passe de 0,492 à 1,038 ms et le P95 de 0,591 à 1,288 ms. L'autre paire complète donne 0,495 puis 1,037 ms en médiane et des P95 de trame de 40,68 puis 24,04 ms. La baisse du temps total est reproductible, le maintien du temps de propagation isolé n'est pas acquis. Le diagnostic avec `DOTNET_TieredCompilation=0` dans les deux seuls processus de contrôle inverse l'écart de propagation (0,684 puis 0,611 ms en médiane, 0,932 puis 0,833 ms au P95). Le profil de compilation à chaud influe donc sur le résultat. Cette expérience ne permet pas d'attribuer l'écart à une méthode précise. Les réglages de livraison restent inchangés.

À 128, CPU de 10,45 à 11,37 % et moteur GPU le plus chargé de 1 à 2 %. Environ 146 Mio de VRAM dédiée et 3,61 Mio partagés dans les deux cas. Aucun gain GPU démontré. Sauvegarde à chaud de 32,93 à 32,87 ms, réouverture de 36,68 à 34,21 ms, 170 900 octets pour chaque archive. À froid, la réouverture passe de 58,66 à 68,44 ms sur cette paire. Les archives portent des identifiants propres à chaque création.

## Diagnostic et corrections

* À 128 clones sur la référence, 100 mouvements ont remplacé 12 800 projections et 12 900 contrôles d'image. La boucle de propagation a alloué 96 Mo et le redessin 1 237 Mo. Le maître change réellement à chaque pas. Les reconstructions pendant la création et les notifications sans changement de contenu étaient évitables.
* Dans `CreateShapeControl`, chaque texte résolvait sa police, mesurait ses glyphes, puis construisait les mêmes contours et décorations. La passe de dessin partage désormais les contours locaux et les métriques par famille résolue, contenu, corps, gras, italique, alignement, marge du trait, décorations et culture. Couleurs, transformations et opacité restent individuelles. Édition, texte sur chemin, boîte V1 et espacement personnalisé gardent leur calcul spécialisé. L'index disparaît à la fin de la synchronisation, y compris sur exception. L'essai isolant cette correction a réduit les allocations du redessin de 1 236 à 643 Mo, avec 12 900 remplacements toujours observés.
* `LinkedCloneReadScope` partage la validation de la source et la comparaison de son état précédent pour une seule lecture synchrone. `CloneGroupControl` conserve le canevas des groupes simples si la projection, la matrice, le parent visuel et les polices correspondent. Un déplacement local invalide le seul groupe concerné. Une modification du maître renouvelle toutes ses projections. Images liées, ombres, vitrail, textes sur chemin et groupes complexes gardent le rendu général. Les contrôles sortis du canevas sont retirés de l'index et sa fermeture le vide. L'essai texte seul utilisait 1 037 Mo privés contre 506 Mo avec l'ensemble des corrections à charge identique.
* Les bitmaps de `DocumentImageControl` disposent déjà d'une table à clés faibles par `ImagePixels`. Les opérations Skia temporaires libèrent leur contexte et le bitmap pleine résolution lorsqu'il est nécessaire. Le banc ne démontre aucun bénéfice d'une surface supplémentaire ou d'un changement de backend. Aucun nouveau cache global, aucune collecte forcée en production.

## Mémoire et fermeture

À 128 copies, après suppression, 100 clones sont encore accessibles avec l'historique, aucune de leurs projections ne l'est. Après purge et fermeture, 12 objets clone restent observables dans les deux versions pendant que le banc possède toujours la fenêtre racine. Cette mesure seule ne permet pas de désigner leur propriétaire. Le test complémentaire conserve le premier atelier et ouvre puis ferme 20 ateliers successifs depuis l'archive V6. Il crée un clone, déplace le maître, tourne le clone, le supprime, annule et rétablit, puis vérifie la scène d'origine. Les références faibles sont interrogées après retour de la méthode de chaque cycle et collecte diagnostique. Les abonnements de fenêtre, l'historique et les caches sont ainsi évalués après disparition des références locales.

Dans chacune des deux séries de 20 cycles, aucune fenêtre secondaire, aucun document secondaire et aucun clone supprimé suivi ne restent accessibles au point de contrôle. Sur la candidate, le tas après collecte passe de 45 568 224 à 45 652 392 octets entre les cycles 1 et 20. Les compteurs passent de 896 à 901 handles, GDI reste à 19 et USER à 42. La mémoire privée fluctue et finit à 666 Mo. À 128 après fermeture, la candidate conserve 40 Mo de tas vivant estimé et 144 Mo engagés, contre 51 et 732 Mo. On ne peut pas attribuer le reste de la mémoire privée à Skia ou à une fuite à partir de ces compteurs.

## Qualification et installation

Les 16 contrôles ciblés et les 567 scénarios de la matrice 2D ont réussi. Les 41 scénarios conditionnels disposent de leurs données et de résultats distincts, y compris les deux formats PSD et XCF. Aucun scénario neutralisé. Les 78 scénarios Studio 3D restent suspendus. Le test supplémentaire de réutilisation a d'abord comparé des textes construits lors de deux insertions distinctes. Il vérifie désormais le partage après une modification commune du maître dans une même passe, puis l'invalidation locale, le changement de texte et la suppression. Les deux TRX sont conservés.

Les sept SHA-256 des textures RGBA 1 440 × 960 correspondent par paire. Les contrôles natifs reproduisent aussi le PNG et le DDS Oreca, le DDS McLaren, les deux TGA d'import PSD et XCF et les TGA de carrosserie et de régions Porsche de la stabilisation. Aucun écart graphique constaté sur ces comparaisons. Les recettes couvrent les transparences, l'historique, les sélections UV, les transformations et la symétrie liée, la persistance V6 et les ateliers indépendants.

Qualification favorable avec la réserve de propagation ci-dessus. Lancement par `OpenDarkLivery.lnk`, PID 16272. Le seul runtime complet est `E:\OpenDarkLivery\Development\desktop-runtime\release-da01846bd98596ea93f8640625033c07ba3e3ab98465f3b474b18b93414b68d3`. Les 102 SHA-256 correspondent à la colonne Candidate de `versions.csv`. DLL principale `097EDE21A97A7C2019371C03F32EF999997A1314DD783128AA31EA02C29357D0`. Captures natives de la fenêtre installée en 3 440 × 1 369, `Accueil.png` et `Atelier-Oreca.png`.

Le secours vérifié `E:\OpenDarkLivery\Recovery\avant-PERFORMANCE-CLONES-001-C1D9A3087CD3` contient les 102 fichiers précédents et les quatre PDB. Pour restaurer après fermeture d'ODL, recopier son contenu avec les chemins relatifs dans `E:\OpenDarkLivery\Development\bin\OpenDarkLivery.Candidate\Release\net10.0`, vérifier la colonne Reference de `versions.csv`, puis relancer le raccourci. Aucune restauration effective pendant la recette.

## Reproduction

Utiliser le [banc 2D](../Qualification/V1-2D/README.md) et le test `GuideCloneWindowsBenchmark`. Le [script des paliers](../Qualification/V1-2D/Measure-Clones.ps1) accepte deux répertoires préparés et une destination nouvelle. La campagne locale a réutilisé un seul dossier de mesure en permutant les cinq fichiers différents et en vérifiant les 102 SHA-256 avant chaque démarrage. Les fichiers `gpu-Reference-*/paliers.json` et `gpu-Candidate-*/paliers.json` contiennent les mesures complètes. Les premiers passages `avant`, `texte`, `reference` et `apres` restent disponibles pour le diagnostic. Les charges ne constituent aucune limite fonctionnelle.

Les preuves locales se trouvent dans `E:\OpenDarkLivery\Development\qualification\ODL-PERFORMANCE-CLONES-001`. Les projets, textures et profils privés restent hors du dépôt.

## Stockage

| Relevé | Avant | Après |
|---|---:|---:|
| Espace libre sur C, en Gio | 695,30 | 695,13 |
| Espace libre sur E, en Gio | 1 651,29 | 1 650,45 |
| Runtime actif, en octets | 77 185 220 | 77 193 412 |
| Dossier du lot avant et après nettoyage et manifeste, en octets | 3 942 806 712 | 813 008 013 |

Le SSD C présente une augmentation nette d'environ 177 Mio tous usages confondus. La mesure initiale est arrondie au centième de Gio. La part propre à ODL n'est pas isolable. Les répertoires de compilation et le cache de paquets sur E ont été réutilisés. Deux sorties temporaires servaient à séparer les essais des binaires en cours de qualification. Le retrait des sorties reproductibles, des miniatures et de 186 doublons vérifiés a supprimé 3 129 980 862 octets logiques avant production du manifeste final. Les liens physiques peuvent réduire le gain réel. Le secours supplémentaire représente 78 750 464 octets. Aucun clone Git ni worktree ajouté.

`doublons.csv` indique pour chaque doublon le chemin conservé et son SHA-256, revérifié après nettoyage. Les états des bancs, les TRX et les preuves distinctes sont conservés. Le manifeste `empreintes-finales.csv` recense 1 105 fichiers, hors lui-même. Son SHA-256 est `0219B20E3355E28C1E599344E3580651BB1D594388DD4783F37D4AA96A9AFFA9`.
