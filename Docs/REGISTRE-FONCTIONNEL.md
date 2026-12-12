# Registre fonctionnel OpenDarkLivery

**V1 — Création et installation des livrées 2D : PRIORITÉ ABSOLUE.**

**Reconstruction 3D autonome : TEMPORAIREMENT SUSPENDUE.**

Périmètre actif du 12 décembre 2026. La V1 privilégie la création sans modèle 3D, l’export natif et le transfert réversible. [Feuille de route](FEUILLE-DE-ROUTE.md)

**Opérationnel** désigne un parcours utilisable et exercé sur un périmètre défini. **Expérimental** désigne une méthode accessible dont les résultats dépendent fortement des entrées. **À qualifier** signale une validation manquante ou limitée.

| Domaine | État | Périmètre et preuves |
| --- | --- | --- |
| Studio UV raster et vectoriel | Opérationnel | Calques, sélection, protections, peinture et export. Import PSD/XCF selon les fonctions du fichier. [Import](ODL-PSD-XCF-IMPORT-007.md), [profils UV](ODL-UX-UV-004.md), [peinture raster](ODL-UX-PAINT-003.md) |
| ODL-UV-IMAGE-IMPORT-001 · Import et cadre UV | Opérationnel | La validation évite la duplication des pixels déjà présents. L’ajustement au cadre respecte les proportions. Un avertissement signale une texture connue incompatible avec l’atlas choisi. |
| ODL-UX-INSTALLATION-AMS2-001 · Installation | Opérationnel | Guide par défaut et accès manuel. Détection Steam, variante, build, aide `-showLiveryIDs`, préflight, confirmation et aperçu facultatif. |
| ODL-AMS2-LIVERY-SELECTOR-002 · Choix visuel | Opérationnel | Lecture locale des ID, découpage et cartes modifiables depuis une capture importée ou collée. Contrôle individuel des lectures incertaines, validation groupée et choix par vignette. Les relevés distinguent le véhicule, la variante et le build. |
| Sauvegarde et restauration | Selon le profil | Sauvegarde avant remplacement et contrôle du reçu et des fichiers en place avant restauration. Pour AMS2, restaurer la miniature avant la carrosserie si elles ont été installées séparément. |
| ODL-UX-PALETTE-001 et ODL-UX-OPACITE-001 · Atelier | Opérationnel | Couleurs contextuelles, bandeau inférieur retiré, glissières de 0 à 100 % et saisie numérique. Un geste validé produit une seule opération d’historique. [Charte UX](CHARTE-UX.md#couleurs-dans-latelier) |
| Accueil, calques et propriétés | Validé par l’utilisateur | Lot 013, trois grandes cartes, cinq cartes avancées et deux onglets avec Propriétés en dessous. Contrôle natif Windows à 3440 × 1440 dans les trois thèmes officiels. [Charte UX](CHARTE-UX.md) |
| Calques, visibilité et format ODL V6 | Opérationnel | Groupes, historique, isolement et restauration. La visibilité de travail est indépendante du verrouillage et de la participation à l’export. Lecture V1 à V6 et texture identique après masquage et restauration sur la recette Peugeot. [Architecture](ODL-ARCHITECTURE.md) |
| Atelier 2D/3D, GPU et navigation | Opérationnel sous Windows | Sélection liée, navigation configurable, repli CPU, mises à jour de texels locales. Linux et macOS natifs à qualifier. [Architecture](ODL-ARCHITECTURE.md) |
| Symétrie, continuité et peinture 3D | Opérationnel | Modèle et UV compatibles requis. Outils de peinture et historique exercés sous Windows. [Studio 3D](ODL-3D-005.md) |
| Studio Photo & Vidéo | Opérationnel selon la configuration | Rendu de photos et trajectoires, vidéo selon le codec et la disponibilité de FFmpeg. [Studio](ODL-3D-006.md) |
| ODL Connect | Opérationnel sur le périmètre essayé | Échange local via l’extension Blender facultative. [Protocole](ODL-3D-007-ODL-CONNECT.md) |
| Catalogue 2D et adaptateurs de simulateurs | Selon le profil et le véhicule | LMU, AMS2, Rally, EVO, iRacing et LibreCorsa. Le catalogue distingue les gabarits, les destinations et les formats disponibles. L’export de la texture reste accessible quand les ressources du paquet natif manquent. [Architecture](ODL-ARCHITECTURE.md) |
| LibreCorsa | Export ZIP et transfert isolé | Gabarits officiels LC-LMDH, LC25, LC26, Mercedes-AMG GT3 Evo et BMW M4 GT3 Evo. La Porsche 963 se crée et s'exporte sans GLB. Affichage dans LibreCorsa Desktop à confirmer. |
| Bibliothèque et UV Match | Opérationnel sur le périmètre vérifié | Paquets locaux par empreinte, liens au véhicule et à l’atlas, transfert à topologie différente validé sur les cas A à C. La référence et les UV sources sont conservées. [Lot 009](ODL-3D-AUTONOMIE-009.md) · [Lot 018](ODL-3D-UV-TRANSFER-018.md) |
| Model Finder et Sketchfab | Mixte | Import et réutilisation hors connexion d’un modèle autorisé exercés. Pistes par variante et sources de moddeurs documentées. OAuth et téléchargement authentifié de bout en bout à qualifier avec un compte configuré. [Lot 008](ODL-AUTOMESH-008.md) · [Modèles automobiles recherchés](ODL-MODEL-FINDER-MODELES-REELS.md) |
| AutoMesh | Expérimental | Silhouettes, reconstruction dense, modes surfaciques, acquisition adaptative et panneaux UV. Les pare-brise 016 et la vitre gauche GT du 017 sont qualifiés dans les assemblages d’essai. [AutoMesh 016](ODL-3D-SIMULATOR-PROVIDER-016.md) · [AutoMesh 017](ODL-3D-HYBRID-017.md) |
| TRELLIS local | Laboratoire | Exécution locale qualifiée sur la RTX 5070. Avec 24,95 % de surface peignable exploitable au mieux, les GLB testés restent insuffisants pour une livrée complète. [Laboratoire 017](ODL-3D-HYBRID-017.md) · [Contrôle UV 018](ODL-3D-UV-TRANSFER-018.md) |
| Géométries d’origine des simulateurs | À qualifier | Les cinq adaptateurs utilisent leurs contrats d’export et de transfert. La fidélité des modèles 3D reste à établir par variante et atlas. Les autorisations de géométrie sont en attente. [Demandes](ODL-3D-UV-TRANSFER-018-PROVIDERS.md) |
| ArmorPaint, PBR et sculpture | Opérationnel sur les chemins testés | Éclairage, graphe, cuisson et canaux, vernis, sculpture locale avec protection des faces mesurées. [Portages](ODL-3D-ARMORPAINT-001.md), [lot 009](ODL-3D-AUTONOMIE-009.md) |

## Échecs historiques

La régression étendue du lot 006 a produit **520 réussites sur 522**. Les deux tests historiques signalés sont `EditingGuideVisibilityHiddenBezierDragAndReloadKeepDocumentAndPreferences` (voie de persistance historique hors contrat de cette candidate) et `GroupedSelectionNearestPieceInsideStructuralAncestors`, variante `browser` (la sélection attendue était vide). La consolidation utilise des contrôles ciblés. Ces deux résultats historiques restent ouverts.
