# ODL-UX-SYMETRIE-001D · Consolidation

14 décembre 2026 · PC-GAMING · bancs Release sur E:.

## Origine des neuf échecs de 001C

La sonde a interrogé l’assembly 2D de la Release canonique 001, d’empreinte `86B303C233235AC74E745A4B177194A62332642FBB5448261E3159005ABF4EB6`. Les résultats de la sonde et les traces du banc Studio sont complémentaires. La Release 001 2D ne contient pas le point d’entrée du showroom testé par le banc Studio.

| Échec de 001C | Cause et correction |
| --- | --- |
| `ActualOdgFileCommandsSaveOpenCancelAndRestoreSavepoints` | Le test attendait une confirmation de remplacement après **Nouveau**. Le binaire 001 appelle déjà `NewWorkshopTab` puis `NewProjectAsync`. Le test vérifie l’onglet vierge, le projet précédent conservé, puis **Annuler** et **Ne pas enregistrer** lors de la fermeture du projet modifié. |
| `BrowserLayerNamePointerKeepsNameEditingAvailable` | Le test cliquait sur un éditeur masqué et attendait un renommage immédiat. La rangée sélectionne au clic simple, puis l’édition explicite passe par **F2** ou le double-clic. Le test vérifie le focus après F2, la saisie dans l’éditeur, la validation par Entrée et la sélection suivante. |
| `BrowserLayerNamePointerDoesNotTurnLayerButtonsIntoSelectionGestures` | Le test ciblait l’ancienne infobulle **Visible / Masqué**. Le binaire 001 contient **Visibilité dans l’atelier**. Le test trouve le bouton par son nom d’accessibilité et contrôle toujours la sélection, la visibilité et l’annulation. |
| `SportUpdatesAnOpenPreviewAndARealExportDialog` | Le banc ouvrait l’aperçu avec Studio 3D désactivé. L’activation de Studio dans l’instance de recette permet de tester le même aperçu visible et la même fenêtre d’export, puis le passage au thème Sport. |
| `RefusesWrongGameVehicleTemplateAndCategory` | Le scénario traitait la BMW M4 GT3 comme absente du catalogue. La sonde 001 confirme sa présence. Le test vérifie désormais la BMW reconnue avec un mauvais gabarit et un identifiant synthétique réellement inconnu. |
| `ClipboardReviewRequiresConfirmedUniqueIdsAndKeepsLocalEvidenceSeparate` | Un abonnement statique au changement de langue a invoqué `RefreshCreationsLanguage` sur une fenêtre d’un autre contexte Avalonia. L’évènement est rattaché à l’instance d’application. Le banc ferme les onglets qu’il a créés. |
| `GameThumbnailsAreDisplayedWithoutChangingTheirFormat` | Le même abonnement statique a déclenché `DockWorkspace.RefreshPanelTitles` depuis le thread de l’application de recette suivante. Les préférences et la notification sont liées à l’instance qui les possède. |
| `VerifiedSlotAndTextureDriveAllThreePages` | Même accès Avalonia inter-thread lors du chargement des libellés, avant le scénario d’installation. Le banc exerce de nouveau les trois étapes et leurs assertions. |
| `ServerCandidatesNeedConfirmationEvenWhenTheirIdsCoincideWithObservedSlots` | Même défaut d’isolation au chargement de la langue, avant les assertions sur les slots. Le test conserve le contrôle de confirmation explicite. |

Les traces identifient des attentes de test incompatibles avec les contrats de 001 et un défaut de cloisonnement des instances de test, dont l’abonnement statique est présent dans 001. Les neuf échecs ont été reproduits dans la campagne 001C puis les neuf scénarios corrigés ont été exécutés avec succès. Une tentative combinant tests headless et showroom natif dans le même processus s’est heurtée à l’initialisation du dispatcher Win32. Les recettes natives démarrent chacune dans un processus dédié.

Les parcours **Nouveau**, les deux contrôles de calques et le rejet BMW relevaient du banc de test. L’aperçu Sport relevait de la configuration de la recette Studio. Les quatre assistants AMS2 combinaient un abonnement applicatif préexistant dans 001 et l’isolation du banc. Aucun des neuf symptômes n’a été attribué au placement, aux corrections locales ou à la persistance des clones.

## Fonctionnel et graphique

- **Oreca 07 PX.** Le banc final vérifie les 17 contrôles ciblés, avec la recette Windows sur la copie du projet propriétaire. Le PNG natif 4 096 × 4 096 a été relu et comparé au tampon d’export. Le motif lié modifie effectivement les pixels de la zone exportée. Le texte, les images, les groupes, les axes horizontal et vertical, la suppression d’un maître avec 64 clones, le partage du raster, la dissociation, les corrections locales et la réouverture V6 sont couverts par le banc ciblé.
- **Porsche 911 RSR-19.** La recette réutilise le projet LMU 005 et son modèle local d’aperçu, marqué **UV à vérifier**. Le motif transparent et son texte sont placés sur l’atlas différent de la Porsche. Le pixel affiché sur une face du showroom réagit au clone, et le tampon RGBA 4 096 × 4 096 du showroom est identique octet pour octet au PNG exporté puis décodé. Cette vérification porte sur la concordance du rendu ODL avec cet atlas d’aperçu.
- **Showroom Oreca.** Le projet du propriétaire contient son gabarit Reiza et aucun modèle 3D. La comparaison physique dans le showroom reste conditionnée à un modèle Oreca 07 autorisé dont l’atlas correspond au gabarit.

Les deux recettes utilisent des copies. Les empreintes des fichiers source ont été contrôlées avant et après les opérations.

## Performances Windows

Mesures de processus sur le canevas natif. La fluidité correspond à l’intervalle entre deux rappels de trame pendant 24 transformations. La propagation mesure la mise à jour des projections des clones après un déplacement du maître. La première mesure disque inclut le démarrage à froid de la sérialisation. La RAM privée et la VRAM dédiée sont mesurées à la fin de chaque palier, sans remise à zéro du processus.

| Clones | RAM privée, Mio | VRAM dédiée, Mio | Trame médiane / P95, ms | Propagation P95, ms | Sauvegarde / réouverture, ms | ODL V6, octets |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 303,3 | 144,7 | 6,06 / 12,10 | 0,21 | 375,7 / 46,2 | 163 266 |
| 16 | 365,5 | 144,3 | 17,19 / 32,69 | 0,65 | 22,1 / 14,0 | 163 947 |
| 64 | 531,9 | 144,3 | 17,01 / 32,28 | 1,13 | 21,9 / 19,1 | 166 883 |
| 128 | 1 017,3 | 144,3 | 28,04 / 59,87 | 1,54 | 47,8 / 22,6 | 170 907 |

Chaque archive contient une seule ressource raster. Le banc vérifie aussi l’identité de l’objet pixels en mémoire pour chaque projection. Le palier 128 atteint près de 60 ms au P95 sur ce scénario Windows. Les nombres de clones sont des points de mesure.

## Banc de non-régression

La campagne définitive passe **630 contrôles généraux et quatre recettes natives exécutées séparément**, soit **634 scénarios distincts, zéro échec**. La matrice confirme que les 626 scénarios de 001C sont couverts. Les 17 contrôles ciblés incluent des scénarios déjà comptés dans la campagne générale. Le lot conserve la distinction entre la campagne et les contrôles visuels sur les véhicules.

L’instanciation directe d’Avalonia par le scénario de typographie pouvait laisser le registre de services et l’horloge de transition associés au thread de test qui l’avait initialisée. Les contrôles AMS2 échouaient ensuite au premier affichage du panneau de propriétés. Le scénario de typographie utilise désormais le dispatcher des recettes headless. Les tests de thème conservent le chargement des préférences réelles dans leur contexte. Les recettes AMS2 attendent aussi la fin de l’écriture de récupération après fermeture, avant de supprimer leur profil temporaire. Cette course Windows a été observée sur un fichier `.pending` encore ouvert après les assertions de l’assistant.

La campagne générale et chaque recette native de symétrie s’exécutent dans des processus distincts. La recette historique Oreca et la recette du clone corrigé réutilisent le projet original en lecture. La fabrication Studio testée porte l’empreinte `3D14F7AC4A0AB88276AE447D50FAFD08E81E9BF70FB99F59B029F1968A2435FD`. [Gestion du contexte de recette dans Avalonia 12.1.1](https://github.com/AvaloniaUI/Avalonia/blob/12.1.1/src/Headless/Avalonia.Headless/HeadlessUnitTestSession.cs)

Les preuves sont sous `E:\OpenDarkLivery\Development\qualification\ODL-UX-SYMETRIE-001D`. Les dossiers véhicule contiennent les captures natives, les projets de recette et les textures exportées. Les mesures brutes figurent dans `performances/paliers.json`.

| Preuve | Résultat consigné |
| --- | --- |
| `reference-001.txt`, `fabrication-001d.txt` | Contrats sondés dans la Release canonique 001 et la fabrication 2D 001D. |
| `campagne-definitive-001D.trx`, `matrice-001D.txt` | Campagne finale, couverture de 001C, agrégation sans double comptage et empreintes des originaux. |
| `clones-oreca-001d-valide.trx`, `oreca-guides-001d.trx` | 17 contrôles ciblés et recette historique des guides, dont les captures après réouverture. |
| `porsche-001d-valide.trx`, `Porsche/mesures.txt` | Recette native Porsche et empreintes des deux tampons RGBA. |
| `performances-windows.trx`, `performances/paliers.json` | Mesures Windows des quatre paliers et contrôle du partage du raster. |

## Décision d’intégration

L’absence de géométrie Oreca compatible empêche de terminer le contrôle canevas–showroom–texture sur ce véhicule. La Release 001 reste installée. Les captures 001D proviennent des recettes de la fabrication de qualification Windows. L’installation de 001D, le lancement de cette fabrication depuis le raccourci Bureau et la réouverture depuis la nouvelle installation restent soumis à cette qualification.

Le raccourci Bureau pointe vers `C:\Dev\OpenDarkLivery\LocalData\Launch-OpenDarkLivery.exe`. Le DLL source de la Release 2D sur E: et celui du seul déploiement marqué canonique portent toujours l’empreinte de 001. La fabrication 2D de recette et les profils temporaires ont été retirés. Les 35 fichiers de preuve totalisent 33 211 042 octets. L’espace libre observé sur E: a diminué de 789 692 416 octets entre les relevés. Cette variation du volume entier ne permet pas d’attribuer tous les écarts au lot. Aucun commit ni push.
