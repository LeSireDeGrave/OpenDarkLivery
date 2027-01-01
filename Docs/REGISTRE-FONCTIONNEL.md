# Registre fonctionnel OpenDarkLivery

## Showroom Premium — V1.0.3

Le propriétaire a validé le showroom sur la candidate locale 1.0.2-showroom.1 issue de v1.0.2. La scène partage les géométries, les matériaux et la livrée active avec le Studio. La caméra est indépendante du plateau. Le mode bibliothèque ne crée pas de document. Les vues non calibrées restent des aperçus.

Les contrôles locaux antérieurs couvrent la Ferrari 296 GT3 2025 d’Assetto Corsa 2014, les quatre décors, la caméra, le plein écran, la rotation dans les deux sens, la pause, l’enseigne affichée ou masquée, les captures PNG 4K et les vignettes. Le retour en 2D a conservé l’identité du document, sa révision et l’empreinte du composite. Aucune conclusion en jeu ni qualification générale du catalogue. [Manuel](MANUEL.md#showroom-premium) · [Notes](RELEASE-v1.0.3.md)

## V1.0.2 stable · 28 décembre 2026

Recettes FIX3, FIX4 et À propos avec CM-ACR validées par le propriétaire. Deux compilations successives sans erreur ni avertissement sur les deux lots. La seconde change uniquement la DLL applicative pour la rubrique, son logo officiel et dix traductions. Lien GitHub ouvert dans Brave. Installation PC Gaming confirmée, V1.0.1 de secours. [Qualification initiale](ODL-V1.0.2-AUTONOMIE-FINALE-001.md) conservée comme historique. La référence finale est l’EXE non signé de 72 905 945 octets, SHA-256 `76e44d3d1fe17a0ed282f5331454507c3a26866a1f50ce0e88badc9c8a54c2c5`. [Notes et limites](RELEASE-v1.0.2.md). Gel fonctionnel maintenu.

## Candidate locale 1.0.2-rc.1 · première ouverture

La Release Windows x64 installée a compilé avec zéro erreur et les six avertissements historiques du Studio 3D. Sur profil isolé, le contrôle du premier démarrage a révélé que le journal de diagnostic créait un dossier avant la reconnaissance du profil. La vérification a été déplacée en amont et le déclenchement automatique a été confirmé sur un nouveau profil vide.

La détection a trouvé six installations Steam. L’assistant a compté 694 références de catalogue, 244 gabarits UV et aucun modèle personnel dans le profil témoin. La sélection, le refus d’un dossier iRacing invalide, la configuration sans simulateur, le redémarrage et la réouverture depuis Aide ont été contrôlés. Sur la copie d’un profil antérieur, les préférences, le favori UV témoin et le catalogue d’associations ont été conservés après accès à la bibliothèque 3D et au parcours de design libre.

Les quatre captures locales correspondent au parcours de la deuxième compilation, à 96 PPP. Le correctif final concerne le moment de la détection du profil. Un changement de DPI envoyé à la seule fenêtre de qualification a également permis de vérifier la mise à l’échelle de ses commandes à 150 %.

L’assistant facultatif utilise les préférences du profil, les manifestes Steam, les catalogues véhicules, les associations de l’atelier, la bibliothèque UV et les modèles personnels. Les choix de dossiers et de simulateurs se valident ensemble. Ignorer ou terminer la configuration met fin à l’ouverture automatique. Fermer la fenêtre sur un profil vierge permet de retrouver la configuration au prochain lancement normal. La commande reste disponible depuis l’accueil et l’aide. La recette utilisateur est en attente.

## Stabilisation 1.0.1-rc.3 · 27 décembre 2026

**Validation utilisateur.** La V1.0.0 Windows (finalisation001) reste la référence validée. La 1.0.1-rc.3 est installée et ouverte pour recette sur PC Gaming. La validation du propriétaire est en attente. Les résultats ci-dessous reprennent les lots de stabilisation 001 (rc.2) et 002 (rc.3). Un contrôle technique réussi vaut pour le scénario et la version indiqués.

| Domaine et fonctions à préserver | Correction, dépendance sensible et contrôle minimal à reprendre si elle change | Niveau de preuve acquis |
|---|---|---|
| Bibliothèque de modèles · retrait, restauration et effacement | **A01** Contrôler la propriété physique du dossier et de ses ressources. Sur copies jetables, interrompre un lot par une jonction et vérifier la remise en place du premier dossier et l’intégrité de la cible. | Contrôle technique réussi en rc.2 |
| Fiches et compatibilité par simulateur | **A02** Renommer après une modification d’association concurrente, puis relire le nom, le véhicule et la variante. **A04** Comparer les quatre états métier aux filtres et libellés, dont « Partiel ». | Contrôles techniques réussis en rc.2 |
| Bibliothèque graphique et sauvegardes | **A03** Sauvegarde et restauration utilisent les mêmes limites. Restaurer une entrée à l’identique et comparer l’empreinte de la sauvegarde précédente après refus d’une nouvelle archive. | Contrôle technique réussi en rc.2 |
| Import et incorporation des modèles personnels | **A05** Modifier un matériau compagnon et vérifier la nouvelle révision, la conservation de l’ancienne et la déduplication d’un GLB autonome. **A06** Relire un modèle incorporé depuis un sous-dossier autorisé et vérifier le refus d’une ressource extérieure à la lecture et à l’incorporation. | Contrôles techniques réussis en rc.2 |
| Matériaux et outils de carrosserie | **A07** L’atlas, la sélection et la commande partagent la règle d’admissibilité. Confirmer une catégorie aérodynamique, vérifier qu’elle reste éditable et qu’un vitrage reste protégé. Conserver la catégorie historique « Ailerons ». | Contrôle technique réussi en rc.3 |
| Images, textures et aperçus | **A08** Le décodage et le redimensionnement dépendent du budget mémoire 2D. Comparer les pixels d’une image non carrée avec alpha et vérifier un refus sur budget simulé. | Contrôle technique réussi en rc.3 sur TGA |
| Composition 2D et export image | **A09** Conserver l’instantané, les codecs, la confirmation et le remplacement atomique. Comparer les octets d’un export témoin, la disponibilité du fil d’interface pendant l’écriture et la remontée d’une erreur de destination. | Contrôle technique réussi en rc.3 sur PNG, comparé à rc.2 |
| Gabarits UV, index et favoris | **A10** Distinguer identité du chemin et empreinte du contenu. Relire l’index Windows et ses favoris, vérifier les alias sur volume insensible et deux fichiers réels différant uniquement par la casse sur volume sensible. | **Qualification partielle** en rc.3. Index et alias Windows contrôlés. Création du répertoire NTFS sensible refusée sur ce poste. Cas physique sensible et validations natives Linux/macOS ouverts. |
| Îlots UV, sélection et projection | **A11** Comparer liste et bande de triangles équivalentes, puis une inversion réelle. Après actualisation du diagnostic d’un ancien atlas, vérifier les identifiants de faces et les fichiers de projection. | Contrôle technique réussi en rc.3 |
| Persistance et rétrocompatibilité | **A12** Aligner la documentation sur le lecteur V1 à V12 et sur le choix du schéma selon le contenu, notamment remplissages V11 et certains effets ou masques V12. Relire ces conditions si le format évolue. | Vérification documentaire réussie en rc.3 |

**Studio 3D.** L’extension officielle évolue à partir de l’existant. Le socle garde le document, son historique, la composition 2D et la persistance. Le raccourci rc.3 démarre avec `--no-desktop-extension` et conserve l’atelier de projection intégré. Avant toute extraction du rendu, vérifier qu’un ancien projet de projection peut être édité en 2D, sauvegardé et rouvert entre sessions en conservant ses pièces, canaux et recettes. Cette parité reste **non qualifiée**. La suppression de l’atelier intégré dépend aussi d’une parité fonctionnelle démontrée.

**Fonction expérimentale.** L’aperçu d’un modèle personnel dont la correspondance avec le gabarit officiel reste à établir conserve ce statut. Le gabarit officiel associé fait référence pour la création et l’export. Une incompatibilité doit être visible et préserver le guide, les cartes techniques et la sortie. La vérification en jeu relève de chaque couple véhicule–simulateur.

Pour les objets, calques, groupes, masques, effets et commandes d’historique, reprendre les témoins documentés d’édition, d’annulation et de réouverture selon la dépendance modifiée. Les rapports détaillent les autres contrôles minimaux par domaine. [Inventaire et dépendances de l’audit](ODL-V1-CODE-AUDIT-001.md#inventaire-à-préserver-dépendances-sensibles-et-contrôles-minimaux) · [Matrice de non-régression du Studio](ODL-STUDIO3D-EXTENSION-ARCHITECTURE-001.md#6-matrice-de-non-régression)

## Référence consolidée du 26 décembre 2026

La référence validée est finalisation001. Les [notes de version](RELEASE-v1.0.0.md) complètent le [bilan de finalisation](ODL-V1-FINALISATION-001.md) ; les sections ci-dessous restent les preuves historiques de leurs lots. L'édition directe sur carrosserie 3D est reportée. Les six profils actifs ne constituent pas une qualification exhaustive en jeu.

## local016 - 20 décembre 2026

Assistant historique restauré pour les six profils actifs, vérifications et assistance communes. Installation LMU transactionnelle avec sauvegarde externe et remplacement EVO explicite, restauration contrôlée. Quatre contrôles techniques ciblés réussis. Recette réelle en jeu ouverte. [Suivi](ODL-V1-INSTALL-UX-CORRECTION-001.md).

## local015 - 20 décembre 2026

Liaisons de transformation intercalques, persistance et historique contrôlés. Installation AMS2 et LMU par le récapitulatif commun, avec preuves de gabarit et commandes de correction ; essais réels en jeu ouverts. Quatre contrôles ciblés réussis. [Suivi](ODL-V1-UX-IMPROVEMENTS-003.md).

## local014 - 20 décembre 2026

Réorganisation native du panneau Calques, transfert des objets et groupes et persistance de la composition. Tests ciblés A, B et C réussis. Vérification ergonomique à la souris et rendu réel Studio en attente de recette utilisateur. [Suivi](ODL-V1-LAYERS-UX-002.md).

## local013 — 20 décembre 2026

Composition des calques et groupes, masques liés et dissociés et égalité avec le PNG contrôlées sur trois scénarios techniques. Export LMU direct contrôlé précédemment en dossier isolé. Candidate installée, recette graphique et validation dans le jeu ouvertes. [Suivi](ODL-V1-LAYERS-BLEND-001.md).

## local012 — 20 décembre 2026

Associations indépendantes et persistantes avec récupération des profils du catalogue. Un DDS AC relu, une variante UV refusée. Export simultané non démontré. [Contrôles](ODL-V1-VEHICLE-IMPORT-002A.md).

## local011 — 20 décembre 2026

Import et export génériques en recette ciblée. Contours, surbrillance croisée, masques, textures rectangulaires, DDS et GLB à deux matériaux contrôlés. Sorties multijeux sous conditions, sans validation en jeu. [Détails](ODL-V1-VEHICLE-IMPORT-002.md).

## Candidate local010 du 20 décembre 2026

| Fonction | Preuve disponible | Limite |
| --- | --- | --- |
| Import et bibliothèque | Trois GLB en lot, deux véhicules réouverts, observation sans UV | OBJ simple et glTF externe contrôlés sur données synthétiques |
| Décoration | Guides et synchronisation sur deux matériaux de deux modèles différents | Pas de verdict général sur les îlots, superpositions ou proportions |
| Associations | Deux profils enregistrés, variante distincte, retour libre | Une déclaration utilisateur reste distincte d’une preuve en jeu |
| Export | PNG et GLB du matériau actif produits sur les deux véhicules | DDS personnel, cumul multimatériau, sorties multijeux et rendu en jeu à qualifier |

Voir le [bilan détaillé](ODL-V1-VEHICLE-IMPORT-001.md). Le parc de 777 dossiers a été conservé. Un profil existant a fait l’objet d’un contrôle ciblé.

## Candidate local009 du 20 décembre 2026

L’écriture sélectionne le schéma selon les données du projet. Les essais de [local009](ODL-PARAMETRIC-PATTERNS-001.md) ont couvert les cas suivants.

| Schéma | Fonction | Contrôle |
| --- | --- | --- |
| V6 | Groupes et participation à l’export | Ouverture d’un témoin |
| V7 | DDS | Ouverture d’un témoin |
| V8 | Finitions | Ouverture d’un témoin |
| V9 | Couleurs liées | Ouverture d’un témoin |
| V10 | Motifs et distributions étendues | Enregistrement et relecture d’un chemin avec clone et d’un remplissage |

Conserver une copie avant édition pour revenir à une ancienne version du logiciel. Un ancien lecteur peut refuser un schéma plus récent.

Les contrôles ciblés des motifs ont couvert quatre modes et 23 motifs. Le parcours Studio sur une Corvette C7 Stingray du profil Assetto Corsa 2014 a contrôlé la synchronisation et la relecture DDS. Aucun verdict en jeu pour ce lot, y compris pour ce véhicule. Les autres profils (LMU, AMS2, Rally, EVO et PMR) restent à qualifier pour ces nouveautés. L’aperçu échantillonné reste approximatif, le Studio se met à jour à la validation et la grille se recalcule sur demande.

## Historique des candidates

La candidate `1.0.0-consolidation2d001` réunit la sauvegarde V6, les matériaux de vitrage ACR et les trois évolutions d’atelier sur le checkpoint des clones `8f34347f`. La recette a observé le passage physique entre 120 et 96 DPI, puis la restauration des deux écrans à 96 DPI. [Bilan de consolidation](ODL-2D-CONSOLIDATION-001.md).

**LMU · Porsche 911 RSR-19.** L’Édition 02 associe un rendu de carrosserie V6 à une carte de matériaux installée séparément. Après Reload, le propriétaire confirme la disparition des empreintes et le raccord des custodes. La candidate Heritage Endurance retire les six portraits et place les millésimes sur des bandes bordeaux en flanc. Les sources et le profil UV qualifié sont conservés. [Mesures, fichiers et état du lanceur](../Qualification/Porsche-LMU-Cartographie-001/Audit-materiaux.md).

**V1 - Création et installation des livrées 2D : PRIORITÉ ABSOLUE.**

**Studio 3D et AutoMesh suspendus.** Les résultats 3D ci-dessous décrivent les travaux antérieurs.

## Q2C · 18 validations visuelles en attente sur 18

[Checkpoint local 003 et restauration](ODL-V1-CHECKPOINT-003.md) · [Fiche des 18 essais](ODL-V1-MULTIDRIVER-DELIVERY-001C.html)

Q2 et Q2B sont qualifiés dans ODL. Les 18 contrôles de livraison isolée ne valent pas verdict en jeu. Les installations temporaires et leurs sauvegardes restent en place. Q2C demeure ouvert, sans promotion de la candidate.

## Q2B · Fenêtre d’équipe et canevas pilote

[Rapport Q2B et captures natives](ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B.md) · [Recette graphique](../Qualification/V1-2D/DeliveryQ2/Q2B.cs)

La fenêtre propose la liste permanente des pilotes, le maître en tête, des filtres d’état, la recherche d’objets et la réinitialisation par propriété. Dans l’atelier UV, le bandeau identifie le pilote. Le glisser-déposer conserve le rendu du maître et des autres pilotes. Les essais couvrent les trois thèmes, la largeur de 540 pixels, les groupes imbriqués, les clones liés, les images transparentes, l’historique et les rendus V6 à 4 096 pixels. Les 18 paquets sont prêts pour le verdict visuel dans les six jeux.

## Q2 - Variantes liées et livraison du 15 décembre 2026

[Rapport Q2, matrice et captures](ODL-V1-MULTIDRIVER-DELIVERY-001.md) · [Banc de recette](../Qualification/V1-2D/DeliveryQ2/README.md)

Sur la candidate 2D locale, les variantes héritent du maître avec des écarts par objet et propriété, des calques personnels, une réinitialisation et une dissociation annulable. Trois pilotes ont été relus en V6. La sélection, l’interruption et la reprise ont été exercées dans le dialogue de série. Les six profils ont produit 18 sorties contrôlées. Les 568 tests généraux et les 42 contrôles graphiques Q1 passent.

Les preuves d’installation et de restauration portent sur des destinations isolées. La sélection et le rendu réels dans les jeux restent soumis au contrôle en jeu. La Release canonique conserve le comportement de Q1. Studio 3D et AutoMesh restent suspendus.

## Q1 - Qualification graphique du 15 décembre 2026

[Rapport interactif et 12 captures](ODL-V1-FUNCTIONAL-AUDIT-001.html) · [Matrice des 67 scénarios](ODL-V1-GRAPHIC-QUALIFICATION-001.csv) · [Corpus et méthode](../Qualification/V1-2D/GraphicQ1/README.md)

Sur la Release optimisée du checkpoint `8f34347`, 52 entrées sont opérationnelles pour les témoins décrits, dont 21 nouvellement qualifiées. Six restent incomplètes, deux non qualifiées, cinq absentes et deux hors V1.

- Les 567 scénarios de référence ont réussi, dont 41 avec données contrôlées séparément. Le contrôle supplémentaire de redessin des clones et les 42 contrôles graphiques Q1 ont réussi.
- Les trois projets V6 conservent leurs objets et donnent zéro différence RGBA sur 50 331 648 positions après réouverture. TGA et PNG conformes. Après encodage DDS BC3, trois pixels alpha diffèrent de 1 sur 255. Les écarts RVB sont détaillés dans le rapport.
- Q1-08 reste à vérifier avec un stylet physique. Q1-51 reste à exercer sur une série complète. Q1-56 identifie un import CDR déclaré mais indisponible faute de convertisseur installé.
- Q1-16, 40, 45, 57 et 58 restent limités aux modes de fusion, ressources, transferts UV et formats décrits. Les opérations externes et propositions de correction figurent dans la matrice.

## Périmètre du registre

Périmètre actif du 15 décembre 2026. La V1 privilégie la création sans modèle 3D, l'export natif et le transfert réversible. [Feuille de route](FEUILLE-DE-ROUTE.md)

**Opérationnel** désigne un parcours utilisable et exercé sur un périmètre défini. **Expérimental** désigne une méthode accessible dont les résultats dépendent fortement des entrées. **À qualifier** signale une validation manquante ou limitée.

| Domaine | État | Périmètre et preuves |
| --- | --- | --- |
| [ODL-PERFORMANCE-CLONES-001 · Atelier 2D](ODL-PERFORMANCE-CLONES-001.md) | Installé le 15 décembre 2026 | 567/567, 20 cycles, 102 empreintes. À 128 clones, P95 de 23,54 ms et 457 Mio privés. Propagation médiane de 1,04 ms contre 0,49 ms auparavant. [Mesures](ODL-PERFORMANCE-CLONES-001-mesures.csv) |
| [ODL-V1-STABILISATION-001 · Release canonique 2D](ODL-V1-STABILISATION-001.md) | Qualifiée et installée le 14 décembre 2026 | 567 réussites sur 567, dont 41 recettes conditionnelles exercées. Les 102 fichiers installés correspondent au banc. Les 20 écarts de la baseline sont résolus. [Détail des écarts](ODL-V1-STABILISATION-001-ecarts.csv) |
| [ODL-V1-BASELINE-001 · Release 2D](ODL-V1-BASELINE-001.md) | Qualification partielle | 102 fichiers livrés reproduits à l’identique. Sur 556 scénarios historiques 2D, 537 réussites et 19 échecs. Sur 11 contrôles supplémentaires, 10 réussites et un écart de version. Les 78 scénarios 3D restent suspendus. [Matrice nominative](ODL-V1-BASELINE-001-matrice.csv) |
| Ateliers, récupération et guides 2D | Contrôles complémentaires réussis | Bascule entre deux projets AMS2 et LMU, reprise après libération du verrou, sept étapes des six guides et restauration isolée AC 2014 et PMR. Les parcours complets d’installation restent partiellement qualifiés. |
| AMS2 · Oreca 07 | Restauration contrôlée après redémarrage | Retour au menu principal du simulateur, sept empreintes conformes et affectations 53 et 55 préservées. |
| [ODL-UX-SYMETRIE-001 à 001F · Clôture](ODL-UX-SYMETRIE-001F.md) | Opérationnel en 2D | Sept contrôles fonctionnels conformes sur Oreca 07 dans AMS2. Slot 53 restauré, slot 55 préservé. Réserve levée sur confirmation visuelle, qui attribue l’écart de teinte à la capture d’écran. |
| [ODL-UX-SYMETRIE-001E · Symétrie dynamique liée](ODL-UX-SYMETRIE-001E.md#performances) | 18 contrôles ciblés réussis sur la Release 2D | Lien au maître, corrections locales, historique et persistance V6. Les 634 scénarios réussis concernent le binaire Studio 001E. RAM et fluidité à 128 clones suivies dans ODL-PERFORMANCE-CLONES-001. |
| [ODL-UX-SYMETRIE-001E · Export de texture](ODL-UX-SYMETRIE-001E.md#oreca-07-dans-automobilista-2) | Export Oreca vérifié | PNG de contrôle et DDS DXT1 natif 4 096 × 4 096 produits à partir de la copie liée Oreca 07. |
| [ODL-UX-SYMETRIE-001E · Livrée dans le simulateur](ODL-UX-SYMETRIE-001F.md) | Rendu validé | AMS2 build 25391793. Les sept fichiers d’origine ont retrouvé leurs empreintes. Le DDS de la Release 2D est identique à celui de la recette. |
| [Showroom ODL · Compatibilité par véhicule](ODL-UX-SYMETRIE-001E.md#oreca-07-dans-automobilista-2) | Oreca réservée | Aucun modèle compatible avec l’atlas Oreca dans ODL. Concordance texture/showroom démontrée pour l’atlas d’aperçu de la Porsche 911 RSR-19 en 001D. |
| Fidélité géométrique des modèles 3D | À qualifier par modèle | Le modèle de recette Porsche porte la mention **UV à vérifier**. La concordance des pixels de texture sur cet atlas ne qualifie pas la géométrie par rapport au véhicule de référence. |
| [ODL-UX-SYMETRIE-001D — Consolidation](ODL-UX-SYMETRIE-001D.md) | Clôturé · historique | 634 scénarios réussis, dont les 17 contrôles ciblés. Export PNG Oreca et concordance showroom/export sur la Porsche 911 RSR-19 vérifiés sous Windows. Mesures de 1 à 128 clones. |
| [ODL-UX-SYMETRIE-001C · Qualification intégrale](ODL-UX-SYMETRIE-001.md#qualification-intégrale--001c) | Clôturé · historique | 17 contrôles ciblés réussis. Campagne générale à 617 réussites sur 626. Les 626 scénarios figurent dans la campagne réussie de 001E. |
| [ODL-UX-SYMETRIE-001B · Ajustement du clone lié](ODL-UX-SYMETRIE-001.md#ajustements-du-clone-lié--001b) | Qualification ciblée sur Windows | Décalage, rotation locale et dimensions corrigées sur la copie liée. Mise à jour du maître, réinitialisation annulable, dissociation et conservation du lien et des corrections à la réouverture ODL V6. |
| [ODL-UX-SYMETRIE-001 · Guides et duplication symétrique](ODL-UX-SYMETRIE-001.md) | Qualifié, Release 2D | Oreca 07 avec axe horizontal et guide vertical d’alignement. Aperçu, trois orientations, lien et dissociation, peinture UV, zoom, historique, ateliers et réouverture ODL V6. 75 tests exécutés avec succès. |
| [ODL-UX-MULTIDOCUMENT-003 · Ajout d’atelier](CHARTE-UX.md#ateliers-par-onglets) | Qualifié | Bouton après le dernier onglet. Sélection annulée sans ouvrir d’atelier, projet AMS2 ouvert directement, atelier Porsche créé à partir du gabarit local et ZIP PMR ouvert dans l’assistant existant. |
| [ODL-UX-MULTIDOCUMENT-002 · Présentation des documents](CHARTE-UX.md#ateliers-par-onglets) | Disposition retenue lors de la recette | Vignettes du contenu sous les commandes communes dans la zone de création, onglet actif en couleur d’accent, titre complet en infobulle et fermeture individuelle. |
| [ODL-UX-MULTIDOCUMENT-001 · Ateliers par onglets](CHARTE-UX.md#ateliers-par-onglets) | Qualifié en fenêtre Windows | Trois ateliers simultanés, une McLaren AMS2 et deux projets Porsche Cup PMR. Calques, guides, sélection, zoom, cadrage et historique indépendants. Copier-coller d’un groupe avec forme, texte et logo, annulation et rétablissement dans la destination. Conflit de fichier détecté, sauvegarde sous un autre nom et réouverture ODL V6. Les trois décisions de fermeture ont été exercées. Export du ZIP Porsche et installation dans un profil de qualification isolé. Captures des thèmes Système, Clair et Sport. |
| [ODL-PMR-ASSISTANT-INSTALLATION-001B · Project Motor Racing](ODL-PMR-ASSISTANT-INSTALLATION-001B.md) | Qualifié sur résultat déclaré | Porsche 911 GT3 Cup (992), parcours Glasurit #54 et ODL 992 - Repères. BMW M4 GT3 EVO disponible en alternative technique. |
| Studio UV raster et vectoriel | Opérationnel | Calques, sélection, protections, peinture et export. Import PSD/XCF selon les fonctions du fichier. [Import](ODL-PSD-XCF-IMPORT-007.md), [profils UV](ODL-UX-UV-004.md), [peinture raster](ODL-UX-PAINT-003.md) |
| ODL-UV-IMAGE-IMPORT-001 · Import et cadre UV | Opérationnel | La validation évite la duplication des pixels déjà présents. L’ajustement au cadre respecte les proportions. Un avertissement signale une texture connue incompatible avec l’atlas choisi. |
| ODL-UX-INSTALLATION-AMS2-001 et ODL-AMS2-INSTALLATION-REGRESSION-001 · Destinations AMS2 | Catalogue rétabli | Les cartes réunissent catalogue, relevés du sélecteur et personnalisations locales. Une carte disponible ne garantit pas un slot vérifié. La confirmation porte sur le véhicule, la variante et le build. Les deux Oreca utilisent des fichiers distincts. |
| ODL-AMS2-ASSISTANT-PREMIUM-001 · Création ODL | Showroom AMS2 · build 25391793 | Oreca 07 LMP2 IMSA, slot 55, et LMP2 Gen 1, slot 53. Pour la Gen 1, seule la vue arrière a été observée et la vignette du sélecteur restait vide. Le rendu des autres destinations reste à vérifier. |
| [ODL-IMPORT-LIVREE-RECUE-001 · J’ai une livrée](ODL-IMPORT-LIVREE-RECUE-001.md) | Réception et restauration vérifiées sur McLaren | Les six jeux partagent les étapes Choisir, Installer et Visualiser et l’accès manuel. Dans AMS2, le DDS reçu a été contrôlé au showroom sur la McLaren 720S GT3 Evo, GT3 Gen 2, slot 54 du build 25391793. La livrée précédente a été restaurée. |
| ODL-RALLY-ASSISTANT-INSTALLATION-001 · Assetto Corsa Rally | Garage et spéciale · build 26756580 | Création ODL sur Peugeot 306 Maxi Kit Car 1997 et ZIP reçu sur Hyundai i20 N Rally2 2021. Les 20 profils servent à la détection. La sauvegarde et la restauration ont été contrôlées en isolation. |
| ODL-ACEVO-ASSISTANT-INSTALLATION-001 · Assetto Corsa EVO | Garage et piste · build 27315482 | Projet ODL et ZIP préparé localement sur deux Abarth 695 Biposto 2022 distinctes. Les PNG natifs et les liaisons locales sont préservés. ODL génère un masque si la livrée ne fournit ni masque ni réglage de zone. Restauration vérifiée sur copies. |
| ODL-LMU-ASSISTANT-INSTALLATION-001 · Le Mans Ultimate | Showroom · build 27233001 | Projet ODL et ZIP préparé localement sur Porsche 911 RSR-19 GTE. Peinture et matériaux validés, paire TGA initiale restaurée à l’identique. Les 35 profils correspondent à 34 PSD. Reconstruction des régions vérifiée en isolation sur Oreca 2024. Publication et course en ligne hors périmètre. |
| ODL-AC-ASSISTANT-INSTALLATION-001 · Assetto Corsa (2014) | Mazda MX5 Cup · build 14923034 | Lagune 14 créée dans ODL et Solar 14 reçue par ZIP préparé localement. Les deux livrées ont été installées séparément. Mise à jour puis restauration de Lagune à l’identique. Les 152 fichiers antérieurs sont restés intacts. Le showroom natif a produit deux photos vérifiées avant de signaler une erreur à la fermeture. Réglages restaurés à l’identique. Validation visuelle confirmée lors de la recette le 13 décembre 2026. Lot clos avec la réserve de fermeture du showroom. |
| [Catalogue AC 2014](ODL-VEHICLE-CATALOG-004.md) | Détection locale | 295 voitures, dont 88 classées officielles, 97 avec déclaration de DLC et 110 mods ou autres véhicules locaux. 147 modèles avec gabarit candidat. La lecture du PSD et la reprise d’une peinture existante dans l’atelier ont été contrôlées sur Mazda. Dossier natif partagé avec Content Manager, interface de ce dernier non qualifiée. |
| ODL-AMS2-LIVERY-SELECTOR-002 · Choix visuel | Opérationnel | Lecture locale des ID, découpage et cartes modifiables depuis une capture importée ou collée. Contrôle individuel des lectures incertaines, validation groupée et choix par vignette. Les relevés distinguent le véhicule, la variante et le build. |
| Sauvegarde et restauration | Selon le profil | Sauvegarde avant remplacement et contrôle du reçu et des fichiers en place avant restauration. Pour AMS2, restaurer la miniature avant la carrosserie si elles ont été installées séparément. |
| ODL-UX-PALETTE-001 et ODL-UX-OPACITE-001 · Atelier | Opérationnel | Couleurs contextuelles, bandeau inférieur retiré, glissières de 0 à 100 % et saisie numérique. Un geste validé produit une seule opération d’historique. [Charte UX](CHARTE-UX.md#couleurs-dans-latelier) |
| Accueil, calques et propriétés | Validé lors de la recette | Lot 013, trois grandes cartes, cinq cartes avancées et deux onglets avec Propriétés en dessous. Contrôle natif Windows dans les trois thèmes officiels. [Charte UX](CHARTE-UX.md) |
| Calques, visibilité et format ODL V6 | Opérationnel | Groupes, historique, isolement et restauration. La visibilité de travail est indépendante du verrouillage et de la participation à l’export. Lecture V1 à V6 et texture identique après masquage et restauration sur la recette Peugeot. [Architecture](ODL-ARCHITECTURE.md) |
| Atelier 2D/3D, GPU et navigation | Suspendu · historique | Sélection liée, navigation configurable, repli CPU, mises à jour de texels locales. Linux et macOS natifs à qualifier. [Architecture](ODL-ARCHITECTURE.md) |
| Symétrie, continuité et peinture 3D | Suspendu · historique | Modèle et UV compatibles requis. Outils de peinture et historique exercés sous Windows. [Studio 3D](ODL-3D-005.md) |
| Studio Photo & Vidéo | Suspendu · historique | Rendu de photos et trajectoires, vidéo selon le codec et la disponibilité de FFmpeg. [Studio](ODL-3D-006.md) |
| ODL Connect | Suspendu · historique | Échange local via l’extension Blender facultative. [Protocole](ODL-3D-007-ODL-CONNECT.md) |
| Catalogue 2D et adaptateurs de simulateurs | Selon le profil et le véhicule | LMU, AMS2, Rally, EVO, Assetto Corsa (2014) et PMR. Le catalogue distingue les gabarits, les destinations et les formats disponibles. L’export de la texture reste accessible quand les ressources du paquet natif manquent. [Architecture](ODL-ARCHITECTURE.md) |
| ODL-PERIMETRE-V1-002 · Programme | Décision du 12 décembre 2026 | iRacing suspendu jusqu’à acquisition, développements conservés. LibreCorsa retiré des simulateurs proposés, anciens projets et historique préservés. [RaceRoom suspendu après étude](ODL-RACEROOM-ASSISTANT-INSTALLATION-001.md). |
| [ODL-RENNSPORT-ASSISTANT-INSTALLATION-001](ODL-RENNSPORT-ASSISTANT-INSTALLATION-001.md) | Faisabilité étudiée le 13 décembre 2026 · développement suspendu | 1.2.21, build 27232068. PSD communautaires et soumissions en compétition documentés. Reprise dès qu’un particulier pourra charger sa texture dans un format documenté et sélectionner la livrée sur une voiture compatible. |
| Bibliothèque et UV Match | Suspendu · historique | Paquets locaux par empreinte, liens au véhicule et à l’atlas, transfert à topologie différente validé sur les cas A à C. La référence et les UV sources sont conservées. [Lot 009](ODL-3D-AUTONOMIE-009.md) · [Lot 018](ODL-3D-UV-TRANSFER-018.md) |
| Model Finder et Sketchfab | Suspendu · historique | Import et réutilisation hors connexion d’un modèle autorisé exercés. Pistes par variante et sources de moddeurs documentées. OAuth et téléchargement authentifié de bout en bout à qualifier avec un compte configuré. [Lot 008](ODL-AUTOMESH-008.md) · [Modèles automobiles recherchés](ODL-MODEL-FINDER-MODELES-REELS.md) |
| AutoMesh | Suspendu · historique | Silhouettes, reconstruction dense, modes surfaciques, acquisition adaptative et panneaux UV. Les pare-brise 016 et la vitre gauche GT du 017 sont qualifiés dans les assemblages d’essai. [AutoMesh 016](ODL-3D-SIMULATOR-PROVIDER-016.md) · [AutoMesh 017](ODL-3D-HYBRID-017.md) |
| TRELLIS local | Suspendu · historique | Exécution locale qualifiée. Avec 24,95 % de surface peignable exploitable au mieux, les GLB testés restent insuffisants pour une livrée complète. [Laboratoire 017](ODL-3D-HYBRID-017.md) · [Contrôle UV 018](ODL-3D-UV-TRANSFER-018.md) |
| Géométries d’origine des simulateurs | Suspendu · historique | Les cinq adaptateurs utilisent leurs contrats d’export et de transfert. La fidélité des modèles 3D reste à établir par variante et atlas. Les autorisations de géométrie sont en attente. [Demandes](ODL-3D-UV-TRANSFER-018-PROVIDERS.md) |
| ArmorPaint, PBR et sculpture | Suspendu · historique | Éclairage, graphe, cuisson et canaux, vernis, sculpture locale avec protection des faces mesurées. [Portages](ODL-3D-ARMORPAINT-001.md), [lot 009](ODL-3D-AUTONOMIE-009.md) |

## Échecs historiques

La campagne historique du lot 006 avait produit **520 réussites sur 522**. Les deux échecs sont clos dans **ODL-CORE-STABILISATION-001**. Le test Bézier exerce la sauvegarde et la réouverture au format ODL et vérifie que les préférences d’affichage restent hors du projet. La sélection du groupe depuis le navigateur est vérifiée par un clic sur la ligne attendue, y compris avec défilement.

Le retournement d’une sélection transformée utilise son centre en coordonnées document. La symétrie assistée prépare sa moitié dans ce même repère puis replace le résultat dans son groupe parent. Les **13 contrôles ciblés** ont réussi sur la Release canonique et sur la construction habituelle des tests. La recette couvre les deux directions, le zoom et le déplacement de vue, les visuels image, texte et forme en groupe, l’historique et la réouverture.
