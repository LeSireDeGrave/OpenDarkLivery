# ODL-LIBRECORSA-002A — Rendu de l’atelier mixte

## Constat

La capture native `artifacts/librecorsa-002/963-LibreCorsa-atelier.png` du lot 002 montre le gabarit et un panneau 3D vide, alors que le projet est indiqué compatible UV + 3D. La photo showroom produite par une commande séparée validait un rendu hors écran. Elle ne suffisait pas à valider l’image présentée par l’atelier.

L’ouverture du fichier « 963 Nuit Boréale » dans la Release 002 installée sur E: a reproduit le panneau vide à 500 ms. À ce moment-là, l’atlas était déjà chargé, le GPU inactif et aucun tampon CPU présenté. Le premier calcul logiciel a pris 2 007,52 ms à 1665 × 1114. La Porsche apparaît sur les captures suivantes. Le lot 002 forçait le logiciel à l’ouverture et excluait le LC-LMDH du chemin OpenGL. Aucun écran vide permanent n’a été observé pendant cette ouverture. [Mesures de la Release 002 installée](../artifacts/librecorsa-002a/avant.log)

## Correctif local

Le moteur OpenGL réutilise ses lots de matériaux, ses tampons, son shader showroom et les mises à jour de texture existantes. Les lots LC-LMDH reconstruisent les positions du repère automobile et utilisent les normales interpolées pour mélanger les trois échantillons des cinq vues du gabarit officiel. Le pilote filtre l’atlas projeté en espace linéaire. Les matériaux protégés suivent leur traitement habituel. Le moteur logiciel reste disponible par le choix existant et en cas d’échec OpenGL.

Les demandes reçues pendant un rendu CPU sont regroupées. L’image en cours peut être présentée, puis la dernière demande est traitée avec les dimensions de l’atelier. Le passage au GPU annule le rendu logiciel devenu inutile.

## Vérifications

- Compilation Windows x64 Release sans avertissement ni erreur.
- Cinq tests ciblés réussis, comprenant la reconstruction des coordonnées automatiques pour les 13 552 faces peinturables, la distinction des lots non peints et des régressions existantes.
- Compilation et édition des liens du shader showroom complet dans ANGLE sur la RTX 5070 avec Direct3D 11. Le contrôle hors écran de 198 échantillons, dont les deux sens de faces, mesure un écart maximal de 1 niveau sur 255 face à la projection CPU. [Journal local](../artifacts/librecorsa-002a/shader-test.txt)

## Qualification sur l’installation E:

La Release 002A a été activée par le raccourci Bureau existant sur le Bureau 2 de PC-GAMING. Le lanceur a retiré le dossier d’exécution géré de la 002. Un seul dossier porte le marqueur de Release active. Le SHA-256 de l’assembly lancé correspond à la compilation Release, `203F74038442DE0F9D70EF4DAF9225D068E17F43C6FEE85836EFDF016A315797`.

La Porsche est visible en atelier mixte dès le relevé à 500 ms après la disponibilité du panneau. La capture et le journal identifient le rendu matériel sur la RTX 5070. Le passage Atelier UV, atelier mixte puis showroom a été rejoué. Le changement de vue et le zoom à la molette ont modifié la caméra. Le moteur CPU a été activé dans le showroom puis dans l’atelier mixte, avant retour au GPU. [Atelier mixte GPU](../artifacts/librecorsa-002a/apres-ouverture-500-ms.png) · [Showroom GPU](../artifacts/librecorsa-002a/apres-showroom-gpu.png) · [Showroom CPU](../artifacts/librecorsa-002a/apres-showroom-cpu.png) · [Journal de la Release 002A](../artifacts/librecorsa-002a/apres.log)

Les captures GPU et CPU réalisées à la même caméra en 1152 × 720 donnent un recouvrement des masques de couleur de 99,82 % pour la bande menthe et 100 % pour la bande ambre. La mesure porte sur le placement des deux bandes. Les 198 échantillons de comparaison du shader mesurent séparément l’écart numérique de projection. [Capture de comparaison GPU](../artifacts/librecorsa-002a/capture-gpu.png) · [Capture de comparaison CPU](../artifacts/librecorsa-002a/capture-cpu.png)

Le masquage d’un calque et la recoloration de la bande dans l’atlas ont modifié la texture effectivement présentée en 3D. Le pinceau a créé un nouveau calque raster depuis la carrosserie. La décoration vectorielle a ajouté le numéro 48 dans le gabarit. La copie de recette a été enregistrée en ODL V6 puis rouverte avec le numéro et l’aperçu GPU. Le préflight a produit un ZIP `lc-lmdh` avec un atlas PNG 2048 × 2048, accepté par le validateur officiel. [Peinture raster](../artifacts/librecorsa-002a/apres-peinture-raster-3d.png) · [Décoration en cours](../artifacts/librecorsa-002a/apres-decoration-3d-en-cours.png) · [Correspondance 2D et 3D](../artifacts/librecorsa-002a/apres-correspondance-2d-3d.png) · [Copie éditable V6](../artifacts/librecorsa-002a/963-002a-recette.odl) · [ZIP](../artifacts/librecorsa-002a/963-002a-recette.zip) · [Validateur officiel](../artifacts/librecorsa-002a/validation-officielle.json)

Les instruments et fichiers de recette restent dans le dossier local ignoré `artifacts/librecorsa-002a`. Le projet original du lot 002 est resté séparé de la copie modifiée pour les tests.
