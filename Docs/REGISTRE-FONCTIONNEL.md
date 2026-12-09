# Registre fonctionnel OpenDarkLivery

État consolidé jusqu'au lot 018. **Opérationnel** désigne un parcours utilisable et exercé sur un périmètre défini. **Expérimental** désigne une méthode accessible dont les résultats dépendent fortement des entrées. **À qualifier** signale une validation manquante ou limitée.

| Domaine | État | Périmètre et preuves |
| --- | --- | --- |
| Studio UV raster et vectoriel | Opérationnel | Calques, sélection, protections, peinture et export. Import PSD/XCF selon les fonctions du fichier. [Import](ODL-PSD-XCF-IMPORT-007.md), [profils UV](ODL-UX-UV-004.md), [peinture raster](ODL-UX-PAINT-003.md) |
| Accueil, calques et propriétés | Validé par l’utilisateur | Lot 013, trois grandes cartes, cinq cartes avancées et deux onglets avec Propriétés en dessous. Contrôle natif Windows à 3440 × 1440 dans les trois thèmes officiels. [Charte UX](CHARTE-UX.md) |
| Calques, visibilité et format ODL V6 | Opérationnel | Groupes, historique, isolement et restauration. La visibilité de travail est indépendante du verrouillage et de la participation à l’export. Lecture V1 à V6 et texture identique après masquage et restauration sur la recette Peugeot. [Architecture](ODL-ARCHITECTURE.md) |
| Atelier 2D/3D, GPU et navigation | Opérationnel sous Windows | Sélection liée, navigation configurable, repli CPU, mises à jour de texels locales. Linux et macOS natifs à qualifier. [Architecture](ODL-ARCHITECTURE.md) |
| Symétrie, continuité et peinture 3D | Opérationnel | Modèle et UV compatibles requis. Outils de peinture et historique exercés sous Windows. [Studio 3D](ODL-3D-005.md) |
| Studio Photo & Vidéo | Opérationnel selon la configuration | Rendu de photos et trajectoires, vidéo selon le codec et la disponibilité de FFmpeg. [Studio](ODL-3D-006.md) |
| ODL Connect | Opérationnel sur le périmètre essayé | Échange local via l’extension Blender facultative. [Protocole](ODL-3D-007-ODL-CONNECT.md) |
| Adaptateurs de simulateurs | Opérationnels selon profils et voitures | LMU et AMS2 ont des recettes de transfert sur des voitures choisies. EVO a une transaction isolée documentée. Pour Rally, l’utilisateur a confirmé l’affichage en jeu de la livrée Peugeot 306 II Maxi. iRacing prend en charge les formats de peinture testés. [Architecture](ODL-ARCHITECTURE.md), [recette Rally](ODL-3D-AUTONOMIE-010.md), [iRacing](ODL-V1-031-IRACING.md) |
| Bibliothèque et UV Match | Opérationnel sur le périmètre vérifié | Paquets locaux par empreinte, liens au véhicule et à l’atlas, transfert à topologie différente validé sur les cas A à C. La référence et les UV sources sont conservées. [Lot 009](ODL-3D-AUTONOMIE-009.md) · [Lot 018](ODL-3D-UV-TRANSFER-018.md) |
| Model Finder et Sketchfab | Mixte | Import et réutilisation hors connexion d’un modèle autorisé exercés. Pistes par variante et sources de moddeurs documentées. OAuth et téléchargement authentifié de bout en bout à qualifier avec un compte configuré. [Lot 008](ODL-AUTOMESH-008.md) · [Modèles automobiles recherchés](ODL-MODEL-FINDER-MODELES-REELS.md) |
| AutoMesh | Expérimental | Silhouettes, reconstruction dense, modes surfaciques, acquisition adaptative et panneaux UV. Les pare-brise 016 et la vitre gauche GT du 017 sont qualifiés dans les assemblages d’essai. [AutoMesh 016](ODL-3D-SIMULATOR-PROVIDER-016.md) · [AutoMesh 017](ODL-3D-HYBRID-017.md) |
| TRELLIS local | Laboratoire | Exécution locale qualifiée sur la RTX 5070. Avec 24,95 % de surface peignable exploitable au mieux, les GLB testés restent insuffisants pour une livrée complète. [Laboratoire 017](ODL-3D-HYBRID-017.md) · [Contrôle UV 018](ODL-3D-UV-TRANSFER-018.md) |
| Géométries d’origine des simulateurs | À qualifier | Les cinq adaptateurs utilisent leurs contrats d’export et de transfert. La fidélité des modèles 3D reste à établir par variante et atlas. Les autorisations de géométrie sont en attente. [Demandes](ODL-3D-UV-TRANSFER-018-PROVIDERS.md) |
| ArmorPaint, PBR et sculpture | Opérationnel sur les chemins testés | Éclairage, graphe, cuisson et canaux, vernis, sculpture locale avec protection des faces mesurées. [Portages](ODL-3D-ARMORPAINT-001.md), [lot 009](ODL-3D-AUTONOMIE-009.md) |

## Échecs historiques

La régression étendue du lot 006 a produit **520 réussites sur 522**. Les deux tests historiques signalés sont `EditingGuideVisibilityHiddenBezierDragAndReloadKeepDocumentAndPreferences` (voie de persistance historique hors contrat de cette candidate) et `GroupedSelectionNearestPieceInsideStructuralAncestors`, variante `browser` (la sélection attendue était vide). La consolidation utilise des contrôles ciblés. Ces deux résultats historiques restent ouverts.
