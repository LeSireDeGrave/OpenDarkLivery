# Feuille de route OpenDarkLivery

**Arbitrage de la Release 2D consolidée.** Le prochain jalon est la décision du propriétaire sur la conservation Git depuis `8f34347f` et le remplacement sur E:. Le plan porte sur 102 fichiers et le retour arrière a été exercé en isolation. Les 18 observations Q2C suivent leur recette distincte. [Bilan de consolidation](ODL-2D-CONSOLIDATION-001.md).

**V1 — Création et installation des livrées 2D : PRIORITÉ ABSOLUE.**

**Studio 3D et AutoMesh suspendus.**

## Parcours V1

**ODL-V1-STABILISATION-001 — Clôturé le 14 décembre 2026.** Les 20 écarts de la baseline sont résolus. La Release 2D `1.0.0-stabilisation001` a réussi les 567 scénarios applicables, dont les 41 recettes conditionnelles avec données. Les 102 empreintes sont identiques entre reconstruction, banc et installation. [Rapport](ODL-V1-STABILISATION-001.md) · [Matrice](ODL-V1-STABILISATION-001-matrice.csv)

Le propriétaire a retenu la présentation des onglets du lot ODL-UX-MULTIDOCUMENT-002.

**ODL-UX-SYMETRIE-001 à 001F — Clôturés le 14 décembre 2026.** Le propriétaire a validé les sept contrôles Oreca 07 PX dans AMS2. La Release 2D installée a réussi 18 contrôles ciblés, dont la réouverture V6, et reproduit le DDS validé. Les 634 scénarios restent la référence de la fabrication Studio 001E. Le propriétaire a confirmé que la capture d’écran expliquait l’écart de teinte. Réserve levée. [Rapport de clôture](ODL-UX-SYMETRIE-001F.md)

Project Motor Racing porte à six le nombre de simulateurs qualifiés. Le propriétaire a validé les deux parcours Porsche du [lot 001B](ODL-PMR-ASSISTANT-INSTALLATION-001B.md).

- **Périmètre du 13 décembre 2026.** Préserver les six simulateurs qualifiés (LMU, Rally, EVO, AMS2, Assetto Corsa 2014 et PMR). iRacing reste suspendu jusqu’à acquisition du simulateur. LibreCorsa est retiré des choix. Conserver les sources, l’historique Git et la lecture des anciens projets.
- Partir du gabarit officiel du véhicule, peindre et décorer sans modèle 3D, rouvrir le projet V6, vérifier la texture finale et livrer au format du jeu. Qualifier la destination, le remplacement confirmé, la sauvegarde et la restauration.
- Réutiliser les recettes acquises. Distinguer export, transfert et affichage dans le jeu pour chaque véhicule. [Registre fonctionnel](REGISTRE-FONCTIONNEL.md)
- Préserver l'organisation validée du lot 013. [Charte UX](CHARTE-UX.md)
- Conserver les acquis de l’atelier 2D. Le catalogue propose six jeux, dont PMR qualifié sur Porsche. L’import limite les copies mémoire et propose l’ajustement au cadre UV. Les couleurs sont contextuelles et les glissières d’opacité permettent un réglage numérique. [Charte UX](CHARTE-UX.md#couleurs-dans-latelier)
- Maintenir les deux entrées de l’[assistant Premium](ODL-IMPORT-LIVREE-RECUE-001.md) pour AMS2, Rally, EVO, LMU, AC 2014 et PMR, avec accès manuel et restauration. Le [registre fonctionnel](REGISTRE-FONCTIONNEL.md) distingue les modèles contrôlés en jeu des profils seulement détectés ou exercés en isolation.
- **ODL-AC-ASSISTANT-INSTALLATION-001.** Catalogue dynamique des voitures installées et gabarits locaux. Qualifier chaque modèle avec sa propre texture. Conserver le répertoire natif partagé avec Content Manager.
- **RaceRoom.** Développement suspendu après l’[étude du build 27115066](ODL-RACEROOM-ASSISTANT-INSTALLATION-001.md).
- **RENNSPORT.** Développement suspendu sur la version 1.2.21. Reprendre dès qu’un particulier pourra charger sa texture et sélectionner sa livrée sur une voiture compatible. [Gabarits, formats et conditions de reprise](ODL-RENNSPORT-ASSISTANT-INSTALLATION-001.md)
- Pour AMS2, conserver le catalogue complet des destinations disponibles et vérifier les correspondances par variante et build. Le rendu de la carrosserie et celui de la miniature se contrôlent séparément.
- Pour Rally et EVO, étendre les observations aux autres modèles au fil des installations. Pour LMU, distinguer l’aperçu local dans le showroom de la publication et de l’assignation en ligne.

## Travaux suspendus

- **Studio 3D et AutoMesh.** Toute qualification future du Studio est suspendue, y compris les essais du repli logiciel sous Linux et macOS natifs et les extensions de couverture par pilote, format ou voiture. Les 78 scénarios historiques dépendants de la 3D sont identifiés dans la [matrice 001](ODL-V1-BASELINE-001-matrice.csv).
- Prioriser les maillages extérieurs autorisés de la Peugeot 306 Maxi Kit Car 1997 dans Assetto Corsa Rally et de la Porsche 911 RSR-19 GTE dans Le Mans Ultimate. Vérifier l’alignement avec le gabarit officiel et comparer des livrées en jeu. Les cinq courriers attendent la validation de l’utilisateur. [Courriers](ODL-3D-UV-TRANSFER-018-PROVIDERS.md) · [Recette Rally](ODL-3D-AUTONOMIE-010.md)
- Qualifier des modèles de moddeurs sur leur propre gabarit d’après l’autorisation publiée et la source importable. [Pistes Model Finder](ODL-MODEL-FINDER-MODELES-REELS.md)
- Tester l’authentification Sketchfab et un téléchargement autorisé avec une configuration OAuth de recette.
- Améliorer la fidélité géométrique des véhicules reconstruits, notamment les proportions et les raccords des pièces. Évaluer les panneaux et les compléments sur des vues indépendantes, avec mesures de forme, de couverture de peinture et de fidélité UV. [Lot 011](ODL-3D-FORM-011.md)
- Réutiliser la recette UV 018 comme contrôle de référence sur les cas A à C. La faible couverture des GLB TRELLIS du cas D clôt cette qualification. Toute nouvelle expérimentation générative fera l’objet d’une décision distincte. [Lot 018](ODL-3D-UV-TRANSFER-018.md)
- Étendre la bibliothèque à partir d’actifs dont la provenance, les droits et la correspondance avec le véhicule sont vérifiés.
- Réserver les modèles reconstruits aux usages que leurs contrôles de forme et d’UV démontrent. Les pare-brise reconstruits et l’amélioration des raccords UV sont validés sur les références de qualification. La fidélité complète des véhicules des simulateurs reste à établir. [Périmètre consolidé](ODL-GIT-CONSOLIDATION-004.md)

## Qualification et livraison

- **[ODL-PERFORMANCE-CLONES-001](ODL-PERFORMANCE-CLONES-001.md) — Installé le 15 décembre 2026.** Les sept paliers de 0 à 256 clones ont été exercés. À 128 clones, le P95 passe de 38,90 à 23,54 ms et la mémoire privée de 1 293 à 457 Mio. À poursuivre, le coût de propagation à chaud et la réutilisation des projections en translation pour viser 16,67 ms au P95. Les paliers restent des charges de qualification.
- Maintenir une installation de référence et des recettes reproductibles. Les composants externes restent facultatifs.

La qualification conditionne la publication de la V1. La feuille de route ne fixe aucune date de publication.
