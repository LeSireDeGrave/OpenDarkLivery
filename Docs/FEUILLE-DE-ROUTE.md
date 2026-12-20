# Feuille de route OpenDarkLivery

## 20 décembre 2026 — local012

Valider la commande Configurer en utilisation réelle. Démontrer la sortie vers deux jeux lorsque deux profils indépendants disposeront de références UV concordantes. Conserver une qualification séparée dans chaque simulateur. [Bilan](ODL-V1-VEHICLE-IMPORT-002A.md).

## 20 décembre 2026 — local011 installée

Reste à valider le parcours manuel des îlots, les grandes textures, les variantes complexes et les exports personnels mono puis multijeux sur profils réels. Qualification en simulateur distincte. [Bilan](ODL-V1-VEHICLE-IMPORT-002.md).

## 20 décembre 2026 — Checkpoint local010

[Import de véhicules](ODL-V1-VEHICLE-IMPORT-001.md) installé pour recette. Avant validation V1, compléter la sélection par îlot et la détection des recouvrements, préserver les proportions rectangulaires et traiter les formats complexes. Qualifier les DDS personnels, le GLB combinant plusieurs matériaux modifiés et les exports simultanés. Vérifier ensuite les résultats dans les jeux accessibles par profil et couple véhicule–atlas. iRacing reste suspendu.

## 20 décembre 2026 — Checkpoint local009

La [candidate local009](ODL-PARAMETRIC-PATTERNS-001.md) attend la recette utilisateur. Conserver rc.1 en production.
Avant la V1, vérifier les gestes et la disposition à plusieurs échelles d’affichage, compléter les aperçus et les exceptions locales des motifs, puis contrôler la synchronisation 3D et les exports sur les couples véhicule–atlas éligibles. Au jalon final, consolider les résultats des six profils et distinguer les essais en jeu des relectures de fichiers. Voir les [règles de qualification](../AGENTS.md).

## Jalons antérieurs

**20 décembre 2026 · Matériaux et finitions en recette.** La [candidate Windows x64 rc.2.local006](ODL-MATERIALS-004.md) reprend [local005 validée](ODL-V1-STABILISATION-GLOBALE-003.md). Utiliser **OpenDarkLivery - Recette** sur le Bureau. La Release rc.1 et son raccourci restent en place.

**Arbitrage de la Release 2D consolidée.** Le prochain jalon est la décision du propriétaire sur la conservation Git depuis `8f34347f` et le remplacement sur E:. Le plan porte sur 102 fichiers et le retour arrière a été exercé en isolation. Les 18 observations Q2C suivent leur recette distincte. [Bilan de consolidation](ODL-2D-CONSOLIDATION-001.md).

**V1 — Création et installation des livrées 2D : PRIORITÉ ABSOLUE.**

**Studio 3D et AutoMesh suspendus.**

## Parcours V1

**Porsche RSR-19.** Recueillir les vues de profil et de trois-quarts de la candidate Heritage Endurance en finition satinée. Le propriétaire a validé les matériaux de l’Édition 02 en showroom. Suivre séparément le chemin périmé du relais d’ouverture des documents ODL. [Dossier de qualification](../Qualification/Porsche-LMU-Cartographie-001/Audit-materiaux.md).

### Q2C · 18 validations visuelles en attente sur 18

[Checkpoint local 003 et restauration](ODL-V1-CHECKPOINT-003.md) · [Fiche des 18 essais](ODL-V1-MULTIDRIVER-DELIVERY-001C.html)

Q2 et Q2B sont qualifiés dans ODL. Les 18 contrôles de livraison isolée ne valent pas verdict en jeu. Les installations temporaires et leurs sauvegardes restent en place. Q2C demeure ouvert, sans promotion de la candidate.

### Q2B · Qualification finale dans ODL

[Campagne Q2B, preuves et fiche de verdict](ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B.md)

La candidate 2D regroupe les fonctions de la maquette approuvée et l’édition sur le canevas par pilote. Les paquets de trois pilotes par simulateur restent isolés. Recueillir séparément le verdict de sélection et de rendu sur piste pour les six jeux. Aucune autre phase engagée.

### ODL-V1-MULTIDRIVER-DELIVERY-001 - Q2 en validation

[Résultats, captures et procédure de verdict](ODL-V1-MULTIDRIVER-DELIVERY-001.md)

Architecture et disposition approuvées. Le modèle existant et la fenêtre Variantes d’équipe ont été étendus sur la candidate 2D. La recette couvre trois pilotes, les six profils, la série de 1 à 32 pilotes et les transactions en environnement isolé. Le verdict en jeu reste à consigner séparément pour chaque simulateur avant de statuer sur la promotion. La Release canonique reste inchangée. Aucun démarrage de S1, U1, P1 ou P2.

### ODL-V1-GRAPHIC-QUALIFICATION-001 — Q1 exécuté le 15 décembre 2026

[Rapport interactif et captures](ODL-V1-FUNCTIONAL-AUDIT-001.html) · [Matrice Q1](ODL-V1-GRAPHIC-QUALIFICATION-001.csv) · [Corpus et preuves](../Qualification/V1-2D/GraphicQ1/README.md)

Trois livrées de 4 096 × 4 096 px relues à l’identique en V6. La qualification ajoute 21 entrées opérationnelles. La pression matérielle et la série multipilote restent à vérifier. L’import CDR est bloqué sur cette installation. Aucun changement de code produit ou de charte UX.

### ODL-V1-FUNCTIONAL-AUDIT-001 — Arbitrages après Q1

67 entrées, 17 domaines et 9 cas d’usage. **Aucun lot suivant lancé.** S1 et U1 restent prioritaires pour les compositions complexes. P1 et P2 concernent la fidélité des effets et la réutilisation entre projets. Toute suite attend l’arbitrage du propriétaire.

| Priorité proposée | Lot | Décision à prendre | Dépendance et recette proposée |
|---|---|---|---|
| Indispensable | Q2 | Candidate réalisée, verdict visuel attendu | Voir le rapport Q2 pour la sélection et le rendu en jeu par véhicule |
| Indispensable | S1 | Étendre le remplacement collectif aux logos vectoriels | Après Q1 et contrôle du PNG, 128 occurrences, verrous et corrections locales préservés |
| Indispensable | U1 | Contrôler les raccords entre bords UV en 2D | Après Q1, paires confirmées sur trois gabarits, décalage maximal proposé de 1 px à 4 096 px |
| Premium | P1 | Prioriser masques, fusion et déformations selon les écarts observés | Après Q1, comparer les composites PSD et XCF aux témoins |
| Premium | P2 | Évaluer la réutilisation entre projets et les gestes répétitifs | Après Q1 et S1, deux projets, dix logos et parcours clavier en fenêtre étroite |
| Facultative | F1 | Arbitrer séparément CDR, empreintes de brosse et filets de dégradé | Selon les besoins et les composants livrables, vérifier sur installation vierge |

Conserver la charte UX validée, les six profils actifs et la suspension de Studio 3D et AutoMesh.

### Jalons validés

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
