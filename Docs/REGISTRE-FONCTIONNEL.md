# Registre fonctionnel OpenDarkLivery

État consolidé jusqu’au lot 013. **Opérationnel** désigne un parcours utilisable et exercé sur un périmètre défini. **Expérimental** désigne une méthode accessible dont les résultats dépendent fortement des entrées. **À qualifier** signale une validation manquante ou limitée.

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
| Bibliothèque et UV Match | Opérationnel | Paquets locaux par empreinte, liens au véhicule et à l’atlas, contrôles et réutilisation. [Lot 009](ODL-3D-AUTONOMIE-009.md) |
| Model Finder et Sketchfab | Mixte | Import et réutilisation hors connexion d’un modèle autorisé exercés. OAuth et téléchargement authentifié de bout en bout à qualifier avec un compte configuré. Les pistes par voiture restent à vérifier. [Lot 008](ODL-AUTOMESH-008.md), [lot 009](ODL-3D-AUTONOMIE-009.md) |
| AutoMesh 001–011 | Expérimental | Silhouettes, reconstruction dense, modes surfaciques, acquisition adaptative, IA locale et panneaux UV. 007 est le choix initial. 010 associe les panneaux 009 et des compléments multivue. 011 calibre des pièces et permet de corriger les proportions. La fidélité globale des véhicules reconstruits reste à améliorer. [Lot 010](ODL-3D-AUTONOMIE-010.md), [lot 011](ODL-3D-FORM-011.md) |
| ArmorPaint, PBR et sculpture | Opérationnel sur les chemins testés | Éclairage, graphe, cuisson et canaux, vernis, sculpture locale avec protection des faces mesurées. [Portages](ODL-3D-ARMORPAINT-001.md), [lot 009](ODL-3D-AUTONOMIE-009.md) |

## Échecs historiques

La régression étendue du lot 006 a produit **520 réussites sur 522**. Les deux tests historiques signalés sont `EditingGuideVisibilityHiddenBezierDragAndReloadKeepDocumentAndPreferences` (voie de persistance historique hors contrat de cette candidate) et `GroupedSelectionNearestPieceInsideStructuralAncestors`, variante `browser` (la sélection attendue était vide). La consolidation utilise des contrôles ciblés. Ces deux résultats historiques restent ouverts.
