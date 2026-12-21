# ODL-V1-PERFORMANCE-001 · local020

**GO INSTALLATION — RECETTE UTILISATEUR EN ATTENTE**

Le 21 décembre 2026, sur Pc-Gaming, la candidate 1.0.0-rc.2.local020 a été installée et lancée depuis le Bureau. Base de travail locale de [local019](ODL-V1-STABILITY-FINAL-001.md), modifications comprises. Aucun commit, push ou changement dans ODG et ODV. Le suffixe de version Git identifie la base commune aux deux versions.

## A · Réactivité des calques

Performance020Tests.NativeLayers utilise une fenêtre Avalonia de test, un document de 4096 × 6144, un fond uni, un dégradé, une image, un rectangle, un dossier, un masque et une fusion Produit. Un passage par version, en millisecondes. Les colonnes de commande mesurent le retour synchrone de la mutation. La dernière colonne inclut aussi le traitement des travaux Avalonia en attente. Le temps jusqu’à l’affichage physique et la cadence d’un geste continu restent à mesurer en recette.

| Action | Commande local019 | Commande local020 | Avec file Avalonia local020 |
| --- | ---: | ---: | ---: |
| Masquer | 643,5 | 65,5 | 91,4 |
| Réafficher | 1037,3 | 33,2 | 56,5 |
| Modifier le fond | 933,6 | 30,1 | 46,3 |
| Déplacer le rectangle | 984,2 | 29,5 | 45,6 |
| Changer l’ordre | 896,9 | 26,5 | 74,2 |
| Renommer | 828,1 | 5,6 | 6,3 |
| Verrouiller | 929,0 | 17,3 | 32,9 |
| Changer de calque actif | 824,7 | 5,8 | 6,6 |
| Modifier l’opacité | 836,2 | 32,5 | 49,4 |
| Supprimer le rectangle | 811,9 | 35,2 | 80,5 |

La sélection déclenchait une composition native de 799 ms et trois vignettes. Le masquage reconstruisait les lignes et produisait six vignettes pour trois calques. L’allocation cumulée sur le fil graphique dépassait 289 Mio par action. Après correction, la sélection, le verrouillage et le renommage ne produisent aucune composition ni vignette sur ce cas. Le changement de fond utilise environ 3 Mio d’allocations gérées sur ce fil pendant la mesure. Ces mesures excluent la mémoire native de Skia et du GPU.

- Document sépare la révision visuelle de la notification générale. Les commandes de calques signalent à l’historique les modifications déjà publiées. ObjectBrowser conserve les lignes lors des changements de visibilité, de verrouillage et de liens. Les modifications structurelles gardent leur reconstruction. La séquence visibilité, annulation, rétablissement puis annulation conserve les mêmes instances de lignes.
- Le canvas fournit un premier rendu de 640 pixels maximum sur le grand côté, puis affine au niveau du zoom et de la densité de l’écran jusqu’à la taille native. Les vues précédentes deviennent obsolètes dès qu’une nouvelle révision les remplace. LayerComposite rend par tuiles interactives de 512 pixels et rend la main au répartiteur Avalonia entre les tuiles. Une seule composition interactive lourde par document peut réserver la mémoire à la fois. Les calques sans visuel évitent une lecture de bitmap vide.
- Studio conserve la résolution native. Le calcul d’empreinte et l’encodage des mises à jour sont hors du fil graphique. La publication vérifie que la vue est active et que le document n’a pas changé. Une erreur de chargement arrête la file de synchronisation de la vue défaillante. Les exports utilisent toujours la composition synchrone native.

Le masquage initial dépasse 50 ms. Les temps des manipulations continues, des masques complexes, des clones et des transformations liées ne sont pas individuellement qualifiés. Les sources communes de référence restent celles du lot précédent. Les optimisations concernent le composite et l’atelier ODL. Pour ODG et ODV, comparer ultérieurement l’invalidation des vignettes sur sélection et la conservation des lignes sur visibilité. Aucun report effectué.

## B · Exactitude et persistance

Après suppression du rectangle, les quatre lectures RGBA de 100 663 296 octets, avant et après correction puis avant et après réouverture ODL, ont la même empreinte SHA-256.

    FACE4D963451C64B3E0DBD50591BAB70727B0CC9CC1275C63798A14D5B386FC9

Le schéma 11, les dimensions natives et les UV restent inchangés. Cette égalité porte sur la composition testée avec transparence, masque et fusion. Aucun essai exhaustif des seize modes ni campagne d’archives.

## C · Mercedes-AMG GT3 Evo – Paul Bracq Tribute

Le contrôle WebView2 a reproduit « TypeError: Failed to fetch » sur une copie de l’import personnel exact. Le GLB de 15 843 428 octets contient 21 matériaux et 29 images, sans URI externe dans les images ou tampons. Le fichier demandé par GLTFLoader est https://vehicle.odl.local/model.glb depuis https://studio.odl.local/index.html.

L’assemblage local019 reprenait index.html du runtime StudioRC1. Sa directive connect-src omettait l’origine virtuelle vehicle.odl.local. La page du dépôt et celle de local018 sont identiques et autorisent déjà cette origine. StudioProduct.targets impose maintenant les deux fichiers index.html et view.js du dépôt et les exclut de la copie générique. La page installée a été comparée au fichier source. Les autres restrictions WebView2 et les originaux sont conservés.

Le premier chargement corrigé a révélé une réservation concurrente de 288 Mio refusée pendant une mise à jour. L’adaptation de la vue au zoom et la sérialisation des rendus interactifs règlent ce conflit sans relever les plafonds mémoire.

Contrôle final sur RTX 5070, en profil isolé, sans simulateur. GLB lu en 465 ms, scène prête en 3,33 s, caméra avant confirmée. La surface amgMercedesAMG_GT3_2020Paint_Material1 compte 35 985 triangles. Trois textures de 4096 × 6144 ont été relues sur GPU, chacune avec zéro octet différent. La peinture a changé l’empreinte et sa suppression a rétabli l’empreinte initiale. Acquittements mesurés avec vérification en 847 ms pour l’ajout et 584 ms pour la suppression. Le changement manuel de matériau, le zoom libre et l’aspect graphique détaillé restent en recette.

## D · Livraison

Compilation Release finale isolée sous E:\OpenDarkLivery\Development\local020, 24 avertissements, zéro erreur. Les mesures se trouvent dans avant.txt, final.txt et studio-final\mesures.json sous cette racine. Le diagnostic initial est dans studio-avant\progression.txt.

- Installation dans E:\OpenDarkLivery\Installations\1.0.0-rc.2.local020\Application avec Avalonia 12.2.2. Processus 21684, fenêtre OpenDarkLivery réactive aux deux contrôles. Version produit 1.0.0-rc.2.local020+4dc358457cc6e21708e2455e0ffb6e3f9b343ccb.
- Le fichier OpenDarkLivery.lnk existait sur le Bureau. Le raccourci officiel utilise maintenant une copie du fichier OpenDarkLivery.ico dans l’installation. Windows a résolu le raccourci et l’exécutable. Retour local019.lnk vise l’exécutable antérieur, avec les mêmes arguments et le profil partagé 1.0.0-rc.1\Profil. Aucun binaire précédent remplacé.
- Inventaire de 777 dossiers via la jonction Parc-local\vehicles vers E:\OpenDarkLivery\StudioData\vehicles. Aucun réimport. Une référence personnelle testée sur une, réussie pour le chargement et la texture. Les six simulateurs et les autres véhicules sont hors campagne, zéro essai en jeu. Aucun verdict de compatibilité générale.

## GLOBAL-AI-TIME-001

Exports locaux versionnés dans artifacts/performance001/ai-time-v1.json et ai-time-v1.csv. Fenêtre partielle observée de 759,514 s dont 28,459 s pour l’installation et le lancement. Les durées se recouvrent. Le temps agent cumulé et les bornes complètes restent non attestés. Aucune estimation ni télémétrie.
