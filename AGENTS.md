# OpenDarkLivery

## RI-ODL-GESTION-VERSIONS-001 — Gestion des installations et maîtrise du stockage

En fonctionnement courant, conserver uniquement la dernière version validée par l'utilisateur et une version précédente opérationnelle de secours. Pendant un chantier autorisé, une candidate supplémentaire peut temporairement exister.

Après validation utilisateur, la candidate devient la référence et l'ancienne référence devient le secours. Nettoyer ensuite les installations obsolètes, les binaires intermédiaires inutiles, les caches reproductibles inutilisés et les anciens raccourcis inutiles. Ne jamais effectuer ce nettoyage avant validation de la nouvelle version et contrôle du retour arrière.

Préserver systématiquement les sources, l'historique Git, les modifications locales non publiées, la documentation, les preuves utiles, les données utilisateur, profils, préférences, livrées, bibliothèques, gabarits UV, modèles 3D, parc automobile, ressources uniques et partagées et installateurs de référence nécessaires. Conserver le raccourci officiel du Bureau et son icône ; actualiser sa cible en place lorsque le déploiement est autorisé.

Identifier les jonctions et liens symboliques avant toute suppression. Ne jamais supprimer une destination physique partagée par plusieurs installations. Cette règle ne concerne pas les checkpoints Git ni l'historique des sources et ne remplace aucune protection existante.

## Mutualisation avant toute création ou amélioration fonctionnelle

1. Rechercher les mécanismes existants.
2. Identifier les autres fonctions qui utilisent ces mécanismes.
3. Mutualiser lorsque cela est pertinent.
4. Éviter la duplication de code et de services.
5. Préserver les comportements déjà validés.

## ODL-V1-UX-COMPLETENESS-001

Avant tout développement, inventorier les composants réutilisables et prévoir le cycle de vie complet des objets concernés. Garantir que leurs propriétés restent modifiables après création et réouverture. Vérifier les verrouillages et les dépendances avant toute modification. Mutualiser les mécanismes génériques compatibles et éviter les développements redondants.

## Règle immuable sur les licences et les composants tiers

- Appliquer les obligations réelles des licences à l’ensemble d’ODL, de ses dépendances et extensions, de ses données et modèles, et de ses futurs développements.
- Conserver la licence GPL-3.0-or-later d’ODL. Respecter les obligations d’attribution, de copyright, de redistribution et de fourniture des sources lorsqu’elles s’appliquent, ainsi que les droits de tiers applicables.
- Ne pas ajouter d’obligation ni d’audit documentaire que les conditions applicables ne requièrent pas. Ne pas demander une autorisation individuelle lorsque la licence existante permet déjà l’usage et l’adaptation envisagés.
- Lorsqu’une réserve bloque le travail, nommer la ressource, la licence, la clause précise et l’obligation non satisfaite. Une incertitude documentaire ne constitue pas à elle seule une interdiction juridique.
- Dès que les conditions applicables sont remplies, clore le contrôle et poursuivre le développement.
- La règle vaut notamment pour LibreCorsa, xatlas, ArmorPaint, TRELLIS, Model Finder, UV Match, AutoMesh et toute dépendance présente ou future. Elle prévaut sur les consignes antérieures incompatibles. Seule une décision explicite de l’utilisateur peut la modifier.

La documentation permanente figure dans [la politique des licences d’ODL](Docs/POLITIQUE-LICENCES.md).


Appliquer les [règles communes de sobriété du stockage](../AGENTS.md#sobriété-du-stockage) aux installations, clones, compilations et preuves de ce projet.

## GLOBAL-COMMON-FEATURES-001

Toute fonction commune à OpenDarkGrave, OpenDarkVector et OpenDarkLivery doit conserver le même fonctionnement, les mêmes gestes, la même ergonomie, les mêmes icônes de fonction, commandes et raccourcis clavier. À données identiques, les résultats graphiques et les scénarios de non-régression doivent être identiques.

Réutiliser les composants communs existants et respecter l’identité et les thèmes de chaque application. Pour les travaux menés dans ODL, comparer avec ODG et ODV et consigner précisément les corrections communes à reporter. Le lot ODL-V1-STABILISATION-GLOBALE-002 ne modifie que le projet ODL et préserve les installations canoniques des trois logiciels.

## ODL — Qualification multivéhicules et multisimulateurs

Règle impérative pour tous les développements et corrections ODL.

- Concevoir les fonctions générales pour chaque véhicule du catalogue et chaque modèle 3D personnel doté des ressources nécessaires. Couvrir Le Mans Ultimate, Automobilista 2, Assetto Corsa 2014, Assetto Corsa Rally, Assetto Corsa EVO et Project Motor Racing.
- Mutualiser les moteurs. Réserver les adaptations documentées de format, de ressources et de rendu aux profils d’intégration. Corriger la cause racine des anomalies. Interdire toute exception destinée à faire réussir un véhicule témoin. Les témoins illustrent les résultats et ne suffisent jamais à qualifier une fonction générale.
- À chaque modification, identifier les composants et dépendances touchés. Privilégier des contrôles automatisés rapides et mutualisés sur les cas concernés. Réutiliser les résultats traçables encore valides lorsque code, profil et ressources concernés sont inchangés. Après correction, rejouer les cas affectés. Ne pas déléguer la recherche des régressions à l’utilisateur.
- Réserver les campagnes globales aux jalons majeurs et à la qualification finale V1. À ces échéances, parcourir tout le catalogue disponible et les modèles personnels. Déterminer l’éligibilité par fonction et tester systématiquement chaque entrée éligible pour les matériaux et finitions, couleurs, textures, importations, transformations, gabarits UV, cartes techniques, rendu 3D, exportation et persistance.
- Distinguer les preuves d’inventaire, d’édition, de rendu Studio, de relecture des exports, d’installation isolée et de vérification réelle dans chaque simulateur accessible. Identifier chaque véhicule non vérifiable et la cause précise. Ne jamais déduire une compatibilité en jeu d’un aperçu, d’un export ou d’un autre véhicule.
- Livrer un bilan par fonction et niveau de preuve, consolidé et ventilé par simulateur, avec les modèles personnels identifiés séparément. Compter le total concerné, les véhicules testés, réussites, échecs, non vérifiables et ceux restant à tester. Préciser les limites, les résultats réutilisés et le périmètre réellement exécuté. Distinguer les références par simulateur des véhicules physiques uniques et les cas hors campagne des blocages techniques.

## ODL-V1-PREMIUM-UX-VALIDATION-001

Préférence explicite de l’auteur : placer chaque commande sur la propriété concernée. Dans Propriétés, présenter un verrou directement sur la ligne correspondante. Éviter les listes de choix, y compris les groupes de cases à cocher dissimulés dans un panneau repliable.

Cette exigence Premium s’applique à chaque fenêtre nouvelle ou modifiée. L’auteur décide de la validation ergonomique finale. Contrôler la fenêtre réellement ouverte à l’échelle Windows disponible, avec les gestes d’un créateur. Examiner ses alignements, ses contrastes, la lisibilité des aperçus et l’espace réellement disponible pour travailler.

Maintenir une hiérarchie visuelle et des espacements cohérents. Garder les catégories stables dans des onglets permanents et les actions essentielles visibles pendant le défilement. Utiliser des cartes uniformes dont chaque aperçu représente son effet, des curseurs associés à une valeur modifiable et les sélecteurs de couleur existants. Éviter les panneaux repliables imbriqués, les titres redondants, les accumulations de boutons et les couleurs criardes. Une liste déroulante convient notamment aux polices, aux modes de fusion et aux catalogues volumineux.

Pour toute future fonction, livrer une interface conçue pour les créateurs de livrées. Une interface technique provisoire ne peut servir d’interface définitive. Présenter directement les actions par catégories, boutons visuels, icônes explicites, curseurs, vignettes et aperçus interactifs selon le geste à accomplir. Réserver les listes déroulantes aux choix pour lesquels elles constituent le contrôle le plus pertinent. Dimensionner chaque fenêtre selon son contenu et supprimer les espaces vides inutiles. Respecter les thèmes et l’identité graphique d’ODL. Employer le vocabulaire des créateurs de livrées et remplacer « raster » dans les libellés utilisateur par le terme adapté, par exemple « peinture », « image » ou « pixels ».

### Éditeurs à aperçu et piles de réglages

Garder le nom de la cible et les actions de validation visibles en haut. Donner à l’aperçu, au catalogue, à la pile et aux paramètres des espaces distincts. Limiter le défilement aux zones qui débordent. Une ligne compacte par effet réunit poignée, visibilité, nom et suppression. Prévoir le déplacement au clavier. Sélectionner une ligne ou changer d’onglet doit préserver le contenu. Présenter uniquement les réglages de la cible active. Une validation globale produit une seule entrée d’historique.

Adapter la résolution de l’aperçu à l’objet et à l’écran. Contrôler texte, image et vecteur à taille normale et réduite, valeurs numériques extrêmes comprises. Vérifier les piles vides et longues dans le thème de l’auteur et un second thème. Regrouper les commandes d’une même barre dans le même conteneur dès leur création pour partager leur alignement et leurs marges.

## ODL-LIVERY-DESIGN-STANDARD-001

Concevoir depuis les volumes du véhicule et les vues en usage. Préparer deux propositions visuelles distinctes, faire valider la direction avant réalisation et documenter les cinq verdicts indépendants. Attribuer une provenance et un état aux données UV. Respecter les zones officielles et les cartes techniques personnalisées. Une décoration doit servir la composition sur une surface visible. Conditionner les fonctions 3D à la qualification du couple véhicule–atlas. [Charte commune ODL et Studio](Docs/ODL-LIVERY-DESIGN-STANDARD-001.md)
