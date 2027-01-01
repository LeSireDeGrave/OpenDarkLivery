# ODL-V1-FINAL-DELIVERY-STABILIZATION-001 — local023

PC Gaming · 21 décembre 2026 · base locale [local022](ODL-V1-UNIFIED-DELIVERY-001.md), version installée vérifiée avant modification.

## Corrections

La fenêtre de livraison reprenait les dimensions, les aides et les ressources du parcours de création. Le mode livraison réutilise désormais les cartes et logos dans une grille de trois colonnes sur deux rangées. Un clic passe au choix du véhicule. Les commandes de création et de gestion des logos restent dans leur contexte initial. Le clic droit sur Installer permet de changer de destination, comme l’indique son infobulle.

ODL consulte les associations enregistrées, les fichiers locaux et les références officielles du profil. La préparation utilise les lecteurs existants et la copie temporaire de livraison. Les blocages identifiés reprennent le composant de précontrôle Ams2Page, avec une action principale, un retour et des détails techniques. Les contrôles d’écriture restent dans les assistants historiques. LiveryGuideJournal garde les configurations dans le profil local, par document, modèle, atlas et matériau. Elles ne sont pas synchronisées entre ordinateurs.

## Contrôles ciblés

**A — Présentation native.** Depuis le Studio, ouverture de la fenêtre Installer ma livrée, six cartes de 235 × 144 DIP dans un client de 758 × 438 à l’échelle observée. Quatre logos disponibles et deux sigles de remplacement (AC et PMR). Choix LMU, retour, annulation et contrôle de l’historique, des calques et de la texture. Capture unique dans `studio-ux/destination.png`.

**B — Six jeux.** Les six sélections ont été activées. Pour chaque jeu, le contrôle a également ouvert et identifié la fenêtre de son assistant dans l’arbre visuel Avalonia, puis l’a fermée sans confirmation. Le contrôle Rally inclut le précontrôle direct avec le guide local Alfa Romeo GTA et la relecture d’une destination enregistrée en profil isolé. Pour les cinq autres, la sélection et la redirection ont été exercées séparément avec des documents de contrôle à l’entrée du routage historique. Cette vérification ne qualifie pas leurs ressources pour une installation.

| Destination | Interface ouverte | Commande détectée |
|---|---|---|
| LMU | ShowLmuPremium | LmuGuideNext |
| AMS2 | ShowAms2InstallationGuide | Ams2GuideNext |
| AC EVO | ShowEvoPremium | EvoGuideNext |
| AC Rally | ShowRallyInstallationGuide | RallyGuideNext |
| AC 2014 | ShowAcPremium | AcGuideNext |
| PMR | ShowPmrPremium | PmrGuideNext |

**C — Mercedes-AMG GT3 Evo – Paul Bracq Tribute.** La référence personnelle unique testée conserve son matériau `amgMercedesAMG_GT3_2020Paint_Material1` et sa texture finale 4096 × 6144. Le PSD officiel `Template_GT3_MercedesAMG_2025.psd` et les dérivés guide, protection et régions ont été retrouvés avec les empreintes enregistrées. Le catalogue indique une préparation incomplète. Le guide LMGT3 mesure 4096 × 4096. Le lien personnel « Bracq Base » ne comporte ni identifiant exact de la Mercedes LMGT3 ni liaison de référence vérifiée. Aucune preuve ne permet d’appliquer la peinture à cet atlas. Les outils d’adaptation du modèle ne fournissent pas de transfert validé de cette livrée. L’écart de dimensions seul ne prouve pas une différence de topologie.

Le contrôle a constaté le refus, la proposition d’export générique, la sortie sans boucle et la conservation du document. Aucune texture étirée. Compatibilité LMU non établie. Aucun simulateur lancé et aucune écriture de recette dans les jeux. Les autres véhicules restent hors campagne.

Preuves A à C sous `E:\OpenDarkLivery\Development\local023`, dans les dossiers studio-ux, studio-route et studio-real. Les moteurs de composition et d’export, le sélecteur de couleurs, les fonds et le schéma 11 n’ont pas été modifiés. Les campagnes antérieures n’ont pas été répétées. Aucune modification d’ODG, d’ODV ou du HP OMEN. Aucun commit, push ni publication.

**D — Installation unique.** Compilation Release isolée sans avertissement ni erreur. Une seule installation dans `E:\OpenDarkLivery\Installations\1.0.0-rc.2.local023\Application`. Lancement par OpenDarkLivery.lnk, processus 31568 réactif aux deux contrôles. Version effective 1.0.0-rc.2.local023+4dc358457cc6e21708e2455e0ffb6e3f9b343ccb avec Avalonia 12.2.2. Retour local022.lnk pointe sur l’exécutable précédent. Icône identique par empreinte, mêmes arguments et profil partagé 1.0.0-rc.1\Profil. Les deux jonctions visent StudioData\vehicles, 777 dossiers inventoriés de chaque côté. Les installations précédentes restent intactes.

## GLOBAL-AI-TIME-001

Exports v1 JSON et CSV dans `artifacts/final-delivery001`. Fenêtre observée de 599,371 s incluant 25,208 s d’installation et de lancement. Durées non additives. Les bornes complètes et le temps agent cumulé restent non attestés.

**GO INSTALLATION — RECETTE FINALE UTILISATEUR EN ATTENTE**
