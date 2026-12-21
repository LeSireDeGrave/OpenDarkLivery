# ODL-V1-UNIFIED-DELIVERY-001 — local022

PC Gaming · 21 décembre 2026 · sources locales de local021. Version livrée vérifiée avant modification sur l’exécutable installé. Références [ressources](ODL-V1-RESOURCE-PIPELINE-001.md), [fonds](ODL-V1-STABILITY-FINAL-001.md), [performances](ODL-V1-PERFORMANCE-001.md) et [couleurs](ODL-V1-COLOR-PICKER-001.md).

## Commandes et parcours

Le pied d’atelier WorkshopDeliveryStrip présente Exporter, Préflight, Installer et Identité de la livrée pour les projets de livrée 2D et Studio. Les commandes de livraison sont accessibles en Texture finale. Un clic droit sur Installer permet de changer de destination. L’export du Studio conserve les commandes DDS du catalogue et les sorties génériques ou par matériau des modèles personnels.

Un projet déjà associé suit le parcours historique. Pour choisir une destination, ODL réutilise les cartes de jeux, catégories, véhicules et ressources de WorkshopCreation en mode sélection. Cette fenêtre ne crée aucun atelier. Elle permet de revenir au véhicule, de fermer la sélection ou d’ouvrir la fiche du modèle. Après résolution, OpenLiveryDeliveryCore conserve le précontrôle et les assistants existants.

| Jeu | Parcours historique | Contrôle spécifique conservé |
|---|---|---|
| LMU | ShowLmuPremium | Paire de TGA, régions et sauvegarde du showroom |
| AMS2 | ShowAms2InstallationGuide | BODY, variante, build et identifiant de slot |
| AC EVO | ShowEvoPremium | Gabarit et voiture sauvegardée |
| AC Rally | ShowRallyInstallationGuide | BODY et dossier de livrée |
| AC 2014 | ShowAcPremium | Garage et texture de carrosserie |
| PMR | ShowPmrPremium | Ressources et sorties du profil disponible |

Les assistants conservent leurs vérifications, options manuelles et mécanismes d’écriture. L’accès à Installer ne valide aucune destination.

## Document et ressources

Pour une autre destination, le rendu du document est capturé dans une copie temporaire de livraison à la résolution de l’atelier. Les objets éditables restent dans la source. Les références techniques du profil sont séparées de la décoration. La recherche du matériau associé tient compte des ateliers de la même session et des matériaux stockés. Une association ambiguë ou exigeant plusieurs surfaces non résolues bloque la livraison automatique. L’export multimatériau reste disponible.

LiveryGuideJournal conserve dans le profil local les destinations par identifiant de document, modèle, atlas et matériau, avec leurs ressources, dimensions et noms de sortie. Les assistants gardent leurs propres choix de dossier, slot et voiture. Les fichiers associés sont revérifiés à la reprise. Ces configurations locales n’accompagnent pas automatiquement un fichier ODL transféré sur un autre PC. Aucun changement de schéma.

## Contrôles ciblés

- **A — Routage.** Quatre boutons visibles en Studio personnel. Ouverture de la sélection par la commande Installer, six cartes de jeux, présélection AMS2, retour et annulation. Calques, historique et empreinte Studio conservés. Les six routes distinctes ont été contrôlées par GuidedInstallationPolicy, avec un profil BODY connu pour AMS2. Le branchement natif a été examiné dans le code. Les six assistants n’ont pas été parcourus intégralement.
- **B — Texture finale.** Sur la copie de la Mercedes-AMG GT3 Evo – Paul Bracq Tribute, matériau amgMercedesAMG_GT3_2020Paint_Material1, reproduction de « Dimensions PNG incohérentes ». RefreshFinalExport passait deux fois la largeur à EncodePng. Les 100 663 296 octets RGBA correspondent à 4096 × 6144. Le dialogue utilise maintenant les deux dimensions du document après contrôle de l’atlas. Le rendu StudioPixels avec protections reste indépendant du cache interactif et du format de sortie du jeu. PNG écrit dans le dossier de qualification et bitmap final tous deux à 4096 × 6144. Passages UV, Création, Texture finale et retour. Ajout puis suppression d’un fond, contrôle GPU et retour à l’empreinte initiale. Un refus mémoire lors d’une autre ouverture a conduit à différer le guide UV provisoire pendant l’adoption du document. La limite mémoire reste inchangée.
- **C — Ressources.** Sur des données de contrôle, relecture après réouverture ODL de deux configurations locales, vérification de ressource et refus d’une empreinte UV différente à dimensions identiques. Encodages en mémoire du BODY Mercedes AMS2 4096 × 4096 avec 13 niveaux, du DDS BODY Rally Alfa 4096 × 4096 et de deux TGA LMU de type 2 sur échantillon 2 × 2. Aucun slot inventé. Aucune écriture de qualification dans un jeu.

Les preuves figurent dans `E:\OpenDarkLivery\Development\local022` sous `studio-avant`, `studio-ac2` et `studio-final` (mesures.json, progression.txt et texture.png pour le dernier). Une référence personnelle testée sur une pour le rendu. La fiche de la Mercedes contient des associations sans preuve suffisante pour autoriser une installation automatique. Les autres véhicules restent hors campagne. Zéro lancement ou installation en jeu pour les six simulateurs. Les variantes d’équipe et les différentes combinaisons de matériaux n’ont pas fait l’objet d’une recette exhaustive. Aucune qualification supplémentaire de PMR.

## D — Installation

Compilation Release finale isolée sans avertissement ni erreur. Application installée dans `E:\OpenDarkLivery\Installations\1.0.0-rc.2.local022\Application`. Lancement depuis OpenDarkLivery.lnk, processus 24028 réactif aux deux contrôles. Version effective 1.0.0-rc.2.local022+4dc358457cc6e21708e2455e0ffb6e3f9b343ccb avec Avalonia 12.2.2. Retour local021.lnk pointe sur l’exécutable précédent. Icône identique par empreinte, mêmes arguments et profil partagé 1.0.0-rc.1\Profil. Les deux jonctions visent StudioData\vehicles, 777 dossiers inventoriés de chaque côté. Aucun binaire précédent écrasé.

Le routage et la composition des livrées sont propres à ODL. Aucun changement de commande graphique commune à reporter dans ODG ou ODV. Aucun commit, push ni publication.

## GLOBAL-AI-TIME-001

Exports JSON et CSV v1 dans `artifacts/unified-delivery001`. Fenêtre partielle observée de 761,042 s, dont 25,915 s pour l’installation et le lancement. Mesures non additives. Les bornes de l’intervention complète et le temps agent cumulé restent non attestés.

**GO INSTALLATION — RECETTE UTILISATEUR EN ATTENTE**
