# ODL-UX-SYMETRIE-001 · Qualification

14 décembre 2026 · OpenDarkLivery 2D sur PC-GAMING.

La recette utilise la livrée **PX - Oreca 07 AMS2** du propriétaire et son atlas Reiza de 4 096 × 4 096. Le guide vertical existant à X = 541,696 mm a été nommé **Alignement des logos**. Le guide horizontal a été placé à Y = 460 mm, puis désigné comme axe et verrouillé. Le centre du logo source est resté à X = 541,867 mm et Y = 281,771 mm. La copie a été placée à Y = 638,229 mm, avec la même orientation. Après dissociation, un ajustement de +12 mm en X et −6 mm en Y a placé la copie à X = 553,867 mm et Y = 632,229 mm. Le SHA-256 du projet source correspond au relevé initial.

## Vérifications

- Dans la fenêtre Windows, la recette a exercé le menu de guide, l’aperçu annulé sans entrée d’historique, l’application à un autre zoom, le cadre de sélection sur la copie liée, la dissociation et l’ajustement. Elle a contrôlé un geste au pinceau et ses deux marques dans le calque raster, l’annulation et le rétablissement, puis l’enregistrement et la réouverture. Elle a également vérifié les deux entrées du bouton **+**, l’indépendance des guides de deux ateliers, le passage à l’axe vertical, le retour à l’alignement et la suppression annulable.
- Les tests de géométrie couvrent les deux axes, les trois orientations, des images, textes et formes dans un groupe transformé, ainsi que la réouverture d’une copie liée. Les tests raster couvrent pinceau, aérographe, gomme, doigt, pot et dégradé avec contrôle du masque de destination.
- Le banc 2D de production a exécuté 75 tests avec succès. La non-régression des assistants s’est limitée aux contrôles isolés, dont la réception AMS2, EVO et Rally ainsi que le transfert LMU. La qualification porte sur l’atelier et le binaire 2D.

## Release et preuves

Le raccourci **OpenDarkLivery** a ouvert une fenêtre répondante depuis la Release canonique sur E:. L’assembly chargé a l’empreinte SHA-256 `86B303C233235AC74E745A4B177194A62332642FBB5448261E3159005ABF4EB6`. La distribution active est sous `E:\OpenDarkLivery\Development\desktop-runtime\release-8df05167e35397d1935eb25733805a70eeeb2f73acc7f251aba1185a1dd79fcf`. La Release précédente est disponible sous `E:\OpenDarkLivery\Recovery\avant-ux-symetrie-001-54a241a5ba96`.

Le dossier de référence `E:\OpenDarkLivery\Development\qualification\ODL-UX-SYMETRIE-001` contient sept captures natives, le projet `Oreca 07 PX - Symétrie.odl`, les mesures et `oreca-native.trx`. Le parcours est décrit dans la [charte UX](CHARTE-UX.md#guides-et-symétrie-dans-latelier-uv).

## Stockage

Les preuves occupent 10 847 566 octets. La Release active occupe 77 175 488 octets. La Release précédente a été déplacée dans Recovery sur E: et sert de point de restauration. Le profil de recette, les dossiers isolés et la sortie recréable du banc Windows ont été retirés. Les répertoires de compilation et de restauration usuels sont réutilisés.

Entre le premier relevé de volume et le relevé de clôture, l’espace libre a diminué de 86 843 392 octets sur C: et de 92 205 056 octets sur E:. Ces mesures portent sur les volumes complets. Elles comprennent l’activité de Windows et des autres applications.

## Ajustements du clone lié · 001B

Sur un clone symétrique, les poignées et les champs **Propriétés** permettent de décaler la copie, de régler sa **rotation locale** et de modifier sa largeur et sa hauteur. Le clone répercute le contenu et le déplacement du maître à travers l’axe choisi lors de sa création. Les corrections restent propres à la copie. Le redimensionnement utilise les axes du document et conserve le centre corrigé.

La chaîne dans **Calques** identifie le clone lié. Son infobulle donne le nom de la source. **Réinitialiser la symétrie**, accessible depuis le menu de la rangée et les commandes de clone, ramène la copie à son placement symétrique calculé. La commande conserve le maître et le lien et peut être annulée. **Rompre le lien** conserve le résultat visible sous forme d’objet indépendant.

Le 14 décembre 2026, trois tests ciblés ont réussi. Les deux tests de géométrie couvrent les axes horizontal et vertical avec un groupe transformé comprenant un texte, une forme et une image. Ils vérifient la mise à jour du contenu du maître, les verrous, la réinitialisation, l’historique, la dissociation et la persistance V6. La recette Windows a exercé les poignées de déplacement, de rotation et de redimensionnement sur le logo PX de l’Oreca 07 du propriétaire. La copie a suivi le déplacement et le changement d’opacité du maître et a conservé après réouverture son décalage d’environ +40,565 mm en X et −17,933 mm en Y, sa rotation locale de 28,848° et son facteur de largeur de 1,26746. La recette a aussi contrôlé l’icône et son infobulle dans **Calques**.

Les preuves se trouvent sous `E:\OpenDarkLivery\Development\qualification\ODL-UX-SYMETRIE-001B`. Le dossier contient la capture native `01-oreca-clone-lie-corrige.png`, la copie `Oreca 07 PX - Clone lie ajuste.odl` et le résultat `clone-corrections.trx`. Le filtre `FullyQualifiedName~GuideCloneCorrections` du projet `Tests/NativeDesktop/OpenDarkLivery.Candidate.Win32.Tests.csproj` exécute la recette 001B. La recette Windows utilise les variables `ODL_CLONE_CORRECTION_SOURCE` et `ODL_CLONE_CORRECTION_OUTPUT`. L’assembly isolé qualifié avait pour SHA-256 `DB3048098FA5189E1CF6AFDF22EAFA30DAEE21D4714E047E6C1349B193FABFDE`. La Release canonique 001 a conservé son empreinte.

Les preuves 001B occupent 9 095 992 octets. La sortie de compilation isolée de 1 749 193 120 octets et le profil de test de 3 250 octets ont été retirés. Entre les relevés de volume, l’espace libre a diminué de 28 684 288 octets sur C: et de 9 887 744 octets sur E:. Ces écarts incluent l’activité du système.

## Qualification intégrale · 001C

14 décembre 2026 · Intégration bloquée par la campagne générale. Le raccourci conserve la Release 001 comme référence installée. L’empreinte de cette Release et le marqueur canonique unique ont été vérifiés sur E:. La condition d’installation de 001C reste ouverte.

| Banc | Résultat | Périmètre |
| --- | --- | --- |
| 2D ciblé, compilation Debug en place sur E: | 17 réussites sur 17 | Axes horizontal et vertical, trois orientations, peinture et masques, ajustement lié, tests V6 et recette Windows sur la livrée PX Oreca 07. Les deux cas de cycle de vie utilisent chacun 64 clones d’un groupe comportant un logo détouré, un texte et une forme vectorielle. |
| Campagne générale Studio, Release de test sur E: | 617 réussites, 9 échecs sur 626 | Campagne lancée sans filtre. Le binaire de cette campagne a été compilé avant la correction du partage des ressources des groupes, validée ensuite dans le banc ciblé. |

Le test de cycle de vie vérifie que les copies d’un groupe conservent le détourage et partagent la même ressource de pixels. L’archive V6 contient une seule ressource raster pour le maître et ses clones. La suppression d’un clone préserve ses frères et son maître. La suppression du maître peut être annulée, emporter les clones sur choix explicite ou conserver leur contenu dans des copies dissociées. Annuler/Rétablir restaure les liens, les objets et leur ordre.

La campagne générale a relevé des échecs dans la commande de document et les savepoints, deux interactions dans les calques, le thème d’une fenêtre d’export, puis l’éligibilité d’un export AMS2. Quatre essais AMS2 ont également échoué sur un accès Avalonia depuis un autre thread. Le désaccord du test de document avec le parcours par onglets et le libellé obsolète recherché par l’un des tests de calques sont observables dans les assertions. Les autres échecs demandent une investigation avant de rouvrir le seuil d’intégration.

La seconde recette véhicule, la comparaison UV–showroom–texture et les captures de 001C installé restent à qualifier. Les preuves existantes sont sous `E:\OpenDarkLivery\Development\qualification\ODL-UX-SYMETRIE-001C`. `campagne-complete.trx` et `clones-oreca.trx` conservent les résultats. Le sous-dossier `Oreca` contient la capture native du banc de test et la copie V6. Le projet PX source a conservé son empreinte.

Les quatre preuves conservées occupent 10 103 409 octets. Les sorties de test recréables et le profil isolé ont été retirés. Les répertoires de compilation usuels ont été réutilisés. Entre le relevé initial et la clôture, l’espace libre a diminué de 18 714 624 octets sur C: et de 48 881 664 octets sur E:. Ces écarts portent sur les volumes complets.
