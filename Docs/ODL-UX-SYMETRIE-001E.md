# ODL-UX-SYMETRIE-001E — Arbitrage et validation native

14 décembre 2026 · PC-GAMING · espaces de compilation existants sur E:.

## Oreca 07 PX dans Automobilista 2

Le propriétaire accepte le showroom natif d’AMS2 pour qualifier cette livrée Oreca. Le contrôle porte sur le résultat en jeu, sur les deux côtés, l’avant, l’arrière et le dessus. La compatibilité du showroom ODL reste une qualification distincte. Le projet PX ne contient pas de géométrie Oreca compatible avec son atlas Reiza.

La copie ODL V6 conserve les corrections locales du clone. Le banc Windows l’a enregistrée et a exporté la carrosserie avec l’encodeur AMS2 d’ODL au format DDS DXT1 4 096 × 4 096. Le PNG de contrôle a la même empreinte qu’en 001D. La transparence du logo est composée dans la peinture exportée. Son aspect dans le simulateur reste à observer.

Le transfert réel, jeu fermé, a pointé temporairement le slot 53 de l’Oreca 07 LMP2 IMSA vers un DDS au nom distinct. Le slot d’origine PX 55 et les DDS existants ont été préservés. Le XML a ensuite été restauré octet pour octet et le fichier de recette a été retiré du jeu. Les sept fichiers d’origine contrôlés ont retrouvé ou conservé leurs empreintes initiales. Le build AMS2 est `25391793`. Le pilotage et la capture du showroom étaient indisponibles dans cette session. La validation visuelle AMS2 reste en attente.

Le DDS utilisé pour ce transfert et le DDS réexporté par la fabrication finale ont la même empreinte SHA-256 `8AFC2621A537A0D1FEF1BB48D780F22005B338D7CD039C1D56C9A1DB349C27B5`. Le dossier de preuve contient `ams2-installation-restauration.json`, la copie de recette V6 et le DDS.

## Performances

Les quatre paliers de 1, 16, 64 et 128 clones sont exécutés chacun dans un processus Windows indépendant. Le banc mesure 24 déplacements du maître, les allocations managées sur le thread d’interface, les intervalles entre rappels de trame, le temps de propagation, les temps de sauvegarde et de lecture V6, la taille et la mémoire du processus. Les mesures de RAM privée incluent le reste de l’application et les réservations du runtime. La mesure après collecte est un relevé de diagnostic.

À 128 clones, le premier relevé compte 3 072 reconstructions de projection et 3 096 créations ou remplacements de contrôles image pendant les 24 déplacements. Les clones partagent le même objet pixels et l’archive contient un seul raster. Le cache d’aperçu de l’image est indexé par cette ressource. La stabilité de la VRAM dédiée dans le relevé de référence ne montre pas de multiplication des textures GPU par clone.

Le canevas et l’index de sélection partagent désormais une projection par clone et un état de référence par maître pendant un même rafraîchissement. Les calculs de bornes de référence sont également mutualisés dans cette portée. Les caches des clones retirés d’une couche ou d’un groupe sont relâchés, de même que les caches de l’atelier qui ferme. Annuler reconstruit le cache à la demande. L’historique conserve toujours les objets nécessaires à la restauration.

| Clones | RAM privée avant / finale, Mio | VRAM dédiée finale, Mio | Intervalle de trame au P95 avant / final, ms | Propagation au P95 avant / finale, ms | Sauvegarde / lecture V6 finales, ms | Taille V6, octets |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 299,6 / 395,9 | 144,3 | 17,91 / 17,26 | 0,14 / 0,19 | 345,7 / 45,6 | 163 269 |
| 16 | 430,8 / 424,5 | 144,3 | 51,99 / 34,58 | 1,18 / 0,81 | 345,8 / 57,2 | 163 950 |
| 64 | 607,2 / 646,4 | 144,7 | 57,67 / 61,02 | 1,47 / 1,41 | 38,6 / 98,4 | 166 877 |
| 128 | 1 099,7 / 1 269,2 | 144,7 | 128,35 / 85,02 | 5,96 / 1,15 | 46,0 / 77,9 | 170 894 |

À 128 clones, les allocations de projection passent de 38,87 à 22,96 Mo et celles du rafraîchissement du canevas de 388,57 à 297,47 Mo sur 24 déplacements. Le P95 du rafraîchissement synchrone passe de 119,77 à 58,03 ms. Les reconstructions dues aux changements de géométrie des enfants et les remplacements des contrôles image se produisent encore. Les relevés ponctuels de RAM privée et la trame à 64 clones ne montrent pas une amélioration systématique.

Après suppression des 128 clones, aucune des 128 projections suivies par référence faible n’est encore vivante après collecte. Cent objets clones restent accessibles avec l’historique. Douze références faibles vers des objets clones restent vivantes après vidage de l’historique et à la fermeture dans la fenêtre d’observation courte. Le relevé de fermeture indique **738,7 Mio de RAM privée** et **53,7 Mio de mémoire managée**. Ces mesures ne déterminent pas la durée ni la cause exacte de cette rétention résiduelle. Les quatre paliers sont des points de mesure. Le banc n’introduit aucun plafond fonctionnel.

Les relevés bruts avant et après correction sont les fichiers `paliers.json` des dossiers `avant-*` et `final-*`. Le relevé intermédiaire `apres-*` isole la première correction de partage des lectures.

## Décision d’intégration

La fabrication finale de qualification porte l’empreinte SHA-256 Studio `2A952712AB9CC97EA3DA260A5259FB5588EDD846E60F9AE977336D78A1F523E6`. Le lot totalise **634 scénarios distincts réussis, zéro échec**. Cela inclut les 630 contrôles généraux, les contrôles ciblés et les recettes Windows séparées. La matrice confirme la présence des 626 scénarios 001C et l’identité des deux projets originaux. Les quatre paliers de performance ont des résultats TRX séparés. Sur la Porsche, la concordance du PNG et de la texture du showroom ODL est de nouveau vérifiée sur l’atlas d’aperçu.

La validation visuelle native d’AMS2 reste nécessaire avant l’intégration canonique. Les vues des logos, des textes, de leur orientation, des corrections locales et des transparences dans le simulateur restent à qualifier. Les captures existantes proviennent d’ODL en recette Windows. La Release 001 reste installée et le raccourci Bureau conserve sa cible.

Les preuves 001E sont sous `E:\OpenDarkLivery\Development\qualification\ODL-UX-SYMETRIE-001E`. Les preuves 001D et leur [rapport](ODL-UX-SYMETRIE-001D.md) restent disponibles.

Les dossiers de campagne et les profils temporaires dédiés ont été retirés. Les 51 fichiers de preuve occupent 42 289 955 octets au relevé de clôture. Depuis le relevé de fin de 001D, l’espace libre a diminué de 115 863 552 octets sur E: et de 234 803 200 octets sur C:. Ces mesures portent sur les volumes entiers. La Release canonique 001 a conservé son empreinte. Aucun commit ni push.
