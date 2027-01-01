# Historique OpenDarkLivery

## V1.0.3 — Showroom Premium

Le Studio 3D et la bibliothèque ouvrent le showroom sur quatre décors. Le plateau motorisé, l’enseigne lumineuse facultative et les réglages photo permettent de composer et de capturer une vue sans interface. La galerie génère les vignettes automatiquement. L’installateur Windows x64 embarque les prérequis Microsoft. [Notes FR / EN](Docs/RELEASE-v1.0.3.md).

## V1.0.2 · 28 décembre 2026

Version stable validée. Distribution autonome de texconv, export PMR corrigé, assistants et ressources des six simulateurs, caches, raccourcis, manuel et découverte de CM-ACR dans À propos. [Notes FR / EN](Docs/RELEASE-v1.0.2.md).

## V1.0.1

Maintenance Windows x64. Protection des modèles, associations et sauvegardes, corrections UV, gestion mémoire des images, exports plus réactifs et Avalonia.Skia officiel 12.2.2. Windows x64 maintenance release with safer model and library operations, UV fixes, memory-aware image handling and responsive export writes. [Notes FR / EN](Docs/RELEASE-v1.0.1.md).

## V1.0.0

Le propriétaire a validé le binaire 1.0.0-rc.3.finalisation001. L’installateur FIX2 a été vérifié en isolation. [Notes de version](Docs/RELEASE-v1.0.0.md).

## Préparation V1 du 26 décembre 2026

Documentation et glossaire complétés ; gestion de deux versions validées et d'une candidate temporaire formalisée. La commande À propos est raccordée et l'éditeur identifié comme Le Sire de Grave. Les moteurs, interfaces de réglages et formats d'export sont préservés. État de livraison dans [le bilan](Docs/ODL-V1-FINALISATION-001.md). À cette étape, la publication restait en attente.

## 1.0.0-rc.2.local018 — 21 décembre 2026

Guides AMS2 en pleine résolution, récupération des associations de la Mercedes GT3 Evo et de la Porsche 963, distinction entre dimensions d’atelier et dimensions BODY du jeu, contrôle des associations entre simulateurs et accès à l’export générique. Candidate installée pour recette utilisateur. [Suivi technique](Docs/ODL-V1-RESOURCE-PIPELINE-001.md).

## 1.0.0-rc.2.local017 — 21 décembre 2026

Récupération des preuves et ressources techniques disponibles pour les profils actifs, vérification du contenu des guides, extraction LMU générique des protections et régions, encodage cohérent des deux TGA non compressés. Trois contrôles ciblés réussis. Candidate installée, recette utilisateur en attente. [Suivi](Docs/ODL-V1-INSTALL-PREFLIGHT-004.md).

## 1.0.0-rc.2.local016 — 20 décembre 2026

Rétablissement de l’assistant d’installation guidé Choisir / Installer / Visualiser pour les six simulateurs actifs. Mode manuel conservé, assistance au précontrôle, destinations et associations mémorisées. Installation directe des deux TGA LMU et remplacement EVO avec sauvegarde et restauration. Candidate installée, recette utilisateur en attente. [Suivi](Docs/ODL-V1-INSTALL-UX-CORRECTION-001.md).

## 1.0.0-rc.2.local015 — 20 décembre 2026

Liaisons de transformation accessibles par une chaîne dans les objets, calques et groupes. Transformation commune, dissociation, historique et sauvegarde native. Parcours d’installation AMS2/LMU simplifié avec vérification des preuves du gabarit et récapitulatif. Candidate installée, recette utilisateur en attente. [Suivi](Docs/ODL-V1-UX-IMPROVEMENTS-003.md).

## 1.0.0-rc.2.local014 — 20 décembre 2026

Glisser-déposer natif des objets, calques et groupes, sélection multiple, repères d'insertion, commandes contextuelles et conservation de l'ordre des groupes vides. Identité, géométrie, liens, historique et composition préservés. Candidate installée, recette utilisateur en attente. [Suivi](Docs/ODL-V1-LAYERS-UX-002.md).

## 1.0.0-rc.2.local013 — 20 décembre 2026

Gestion des calques, groupes imbriqués, fusion, masques éditables, fondus et vignettes. Composition partagée et export direct LMU avec remplacement des deux TGA. Candidate installée pour recette utilisateur. [Suivi](Docs/ODL-V1-LAYERS-BLEND-001.md).

## 1.0.0-rc.2.local012 — 20 décembre 2026

Suggestions du catalogue par jeu, reprise des données techniques, contrôle des UV sur maillages, configuration par destination et DDS protégé via profil Studio. [Recette et limites](Docs/ODL-V1-VEHICLE-IMPORT-002A.md).

## 1.0.0-rc.2.local011 — 20 décembre 2026

Contours et sélection d’îlots, confinement et signalement des recouvrements, filtres, ateliers par matériau, dimensions rectangulaires, DDS et GLB combiné. Précontrôle des cibles de jeu. [Recette et réserves](Docs/ODL-V1-VEHICLE-IMPORT-002.md).

## 1.0.0-rc.2.local010 — 20 décembre 2026

- Import GLB, glTF et OBJ depuis des fichiers ou un dossier, traitement séquentiel, détection des doublons et vignettes.
- Bibliothèque persistante avec identité commune, modèles libres et variantes techniques par simulateur.
- Gabarit visible dès l’ouverture à partir des UV disponibles. Décoration par matériau, calque d’origine protégé et synchronisation 2D/3D.
- Export générique PNG, DDS et GLB. Les essais du lot ont couvert le PNG et le GLB du matériau actif.

[Recette et limites du checkpoint privé](Docs/ODL-V1-VEHICLE-IMPORT-001.md). La qualification V1 se poursuit.

## 1.0.0-rc.2.local009 — Checkpoint de recette du 20 décembre 2026

- [Stabilisation de l’atelier, bibliothèques et DDS](Docs/ODL-V1-STABILISATION-GLOBALE-003.md)
- [Matériaux et finitions](Docs/ODL-MATERIALS-004.md) et [outils de couleur](Docs/ODL-COLOR-PALETTES-001C.md)
- [Couleurs liées](Docs/ODL-LINKED-COLORS-001.md) et [répétitions et motifs](Docs/ODL-PARAMETRIC-PATTERNS-001.md)

Les mentions d’absence de publication dans les rapports décrivent les essais d’origine. Ce checkpoint conserve les sources et laisse la Release rc.1 en place.

## Consolidation des lots 012 à 018

- **AutoMesh FORM-012**. Ajustement des surfaces courbes avec protection des correspondances UV mesurées. [Architecture](Docs/ODL-ARCHITECTURE.md)
- **AutoMesh 014 à 016**. Panneaux ajustés sous contraintes UV, diagnostic des géométries concurrentes et reconstruction calibrée des pare-brise. [Panneaux](Docs/ODL-3D-FORM-014.md) · [Maillage](Docs/ODL-3D-MESH-015.md) · [Pare-brise](Docs/ODL-3D-SIMULATOR-PROVIDER-016.md)
- **AutoMesh 017**. Qualification de la vitre latérale gauche de la GT et exécution locale de TRELLIS en laboratoire. [Lot 017](Docs/ODL-3D-HYBRID-017.md)
- UV Match projette l’atlas d’un modèle autorisé sur une géométrie retriangulée, avec vérification des îlots, reconstruction des coutures établies et conservation des UV d’origine. Les comparatifs sur références autorisées couvrent les étapes A à D. [Résultats et limites du transfert surfacique](Docs/ODL-3D-UV-TRANSFER-018.md)
- Model Finder enrichit les pistes par variante et conserve la provenance des modèles de moddeurs. Les demandes d’un maillage extérieur doté des UV officiels sont prêtes pour les cinq simulateurs. [Pistes](Docs/ODL-MODEL-FINDER-MODELES-REELS.md) · [Courriers](Docs/ODL-3D-UV-TRANSFER-018-PROVIDERS.md)
- **Git Consolidation 004**. Inventaires de la Release Windows x64 et du laboratoire, audit de l’historique sortant et recette ciblée. [Rapport](Docs/ODL-GIT-CONSOLIDATION-004.md)

## Consolidation jusqu’au lot 013

- **ODL-3D-AUTONOMIE-010**. Reconstruction hybride qui combine les panneaux UV du 009 et les compléments multivue sans UV de peinture. Contrôles de placement, d’orientation, d’échelle et de raccord des décors. Le Model Finder peut rouvrir une correspondance UV documentée pour le même véhicule et le même atlas. [Lot 010](Docs/ODL-3D-AUTONOMIE-010.md)
- **ODL-3D-FORM-011**. Pièces ajustées par observations et cotes, profils de forme éditables, retouche native par cage ou sculpture et comparatif sur des références autorisées. La fidélité des carrosseries reconstruites reste à améliorer. [Lot 011](Docs/ODL-3D-FORM-011.md)
- **Peugeot 306 II Maxi Kit Car**. Livrée raster et vectorielle exportée et installée à partir du template officiel. Affichage confirmé lors de la recette dans le sélecteur, au parc d’assistance et au départ d’une spéciale d’Assetto Corsa Rally. La qualification du maillage 3D Peugeot reste ouverte.
- **ODL-UX-ACCUEIL-002, ODL-UX-CALQUES-003 et ODL-UX-FINAL-013**. Trois grandes cartes et cinq cartes avancées, deux onglets de calques dans la même zone et Propriétés en dessous. Visibilité globale réversible et participation à l’export indépendante. [Charte UX](Docs/CHARTE-UX.md)
- **Persistance ODL V6**. Groupes de calques et participation à l’export indépendante, avec lecture des projets V1 à V5 et choix automatique de la version d’écriture selon les données.

## Consolidation jusqu’au lot 009

- Studio UV raster et vectoriel avec profils échangeables, import PSD/XCF, protections et couvertures d’îlots.
- Atelier mixte synchronisé. Navigation configurable, rendu GPU avec repli CPU, symétrie et raccords projetés, pinceau et décorations sur la surface 3D.
- Studio Photo & Vidéo avec trajectoires, rendus et exports. ODL Connect échange des paquets locaux avec Blender.
- Cinq adaptateurs de simulateurs, bibliothèque automobile locale, import et cache des modèles autorisés, Sketchfab facultatif et contrôles UV Match persistants.
- AutoMesh 001–002 par silhouettes. 003 introduit les mires UV et la reconstruction dense calibrée. 004–005 combinent profondeur et enveloppe. 006 apporte les méthodes surfaciques et les panneaux. 007 guide l’acquisition et affine les panneaux raster. 008 expérimente la profondeur IA locale. 009 déforme les panneaux UV sous contraintes et améliore la couverture de peinture mesurée.
- Rendu et falloff issus d’ArmorPaint, matériaux nodaux, peinture PBR multicanal, sculpture, vitrage et vernis. Les capacités suivent le format, la mémoire et le matériel disponibles.
- Conservation des preuves de compatibilité par véhicule, des attributions et des licences. Les échecs historiques et le niveau de validation figurent au [registre fonctionnel](Docs/REGISTRE-FONCTIONNEL.md).
