# ODL-V1-UX-IMPROVEMENTS-003 — local015

**GO installation — recette utilisateur en attente.** Candidate privée installée le 20 décembre 2026 à 23 h 19 sur le PC Gaming. Le raccourci officiel ouvre local015 et le processus répond. Avalonia 12.2.2, local014 et les 777 dossiers automobiles sont préservés. Un raccourci Retour local014 est conservé dans le dossier local015. Aucun commit ni push.

## Liaisons de transformation

La chaîne intégrée aux lignes des objets, calques et groupes active ou désactive un ensemble commun de transformation par document. Une sélection qui recoupe cet ensemble entraîne les autres éléments liés. Les chaînes de calques et groupes couvrent leur contenu transformable. Les éléments gardent leur identité et leur hiérarchie. Les transformations communes utilisent les contrôleurs existants et les matrices documentaires, y compris les gestes, les champs numériques de position et de taille et les commandes de rotation. Une sélection contenant un parent et un descendant est ramenée aux racines pour éviter une transformation double. Les verrous sont contrôlés sur l'ensemble concerné ; les ressources techniques et les masques de composition sont préservés. Les liaisons ordinaires et les clones de symétrie ont des propriétés distinctes. Les liens sont enregistrés dans l'archive et suivis lors du renommage ou déplacement d'un groupe.

Les calques de peinture raster à tuiles verrouillées, la peinture de base fixe et les ressources techniques ne peuvent pas être liés pour une transformation géométrique : leurs positions font partie du gabarit et de la structure d'édition des pixels. La chaîne indique cette incompatibilité. Un groupe comportant un tel calque fixe est également protégé. Les calques de dessin, textes et images éditables sont concernés.

## Installation des livrées

L'entrée Installer pour AMS2 accède directement au panneau commun réunissant le véhicule, le slot vérifié, les dimensions, les contrôles de ressources et la destination. Pour LMU, le bouton d'export direct ouvre le même récapitulatif et déclenche ensuite l'écriture transactionnelle des deux TGA, avec restauration en cas d'échec. La confirmation technique supplémentaire de transfert AMS2 est supprimée après acceptation de ce récapitulatif. Le contrôle transactionnel des fichiers et la sauvegarde restent actifs. L'installation AMS2 réussie est annoncée dans l'atelier.

Le précontrôle automatique réutilise les preuves associées aux ressources exactes du catalogue et aux profils officiels, ou compare les ressources intégrées avec un gabarit officiel local identifiable. Une identité visuelle, un nom de fichier ou des dimensions seuls ne satisfont pas la vérification. Pour un projet dont la preuve manque, la commande Vérifier le gabarit et les ressources ouvre les paramètres de l'atelier. Pour AMS2, elle permet de comparer le guide intégré avec le fichier choisi et son empreinte officielle lorsqu'elle est connue. Les profils spécialisés des autres simulateurs conservent leurs options propres et bénéficient du contrôle de preuve commun lorsque pertinent. Aucune compatibilité réelle en jeu n'est déclarée sur cette base.

## Compatibilité des archives

BrowserFolderSlots est conservé pour l'ordre des groupes vides. Les archives antérieures sont ouvertes par local015. Les liaisons sont enregistrées dans la propriété optionnelle TransformationLinks ; elles survivent à la sauvegarde, à la réouverture et à l'historique. Les lecteurs stricts anciens qui ne connaissent pas l'une de ces propriétés peuvent refuser un projet récent qui la contient. local014 connaît BrowserFolderSlots et ne connaît pas TransformationLinks. Les archives originales et les installations antérieures restent disponibles pour le retour arrière, sans migration forcée.

## Contrôles techniques ciblés

| Contrôle | Résultat |
| --- | --- |
| A | Trois objets répartis sur deux calques, liaison de groupe, enfant et calque, déduplication, déplacement commun, verrou, dissociation et Undo. |
| B | Sélection explicite conservée, transformation affine commune de translation, rotation et échelle, Undo/Redo, puis dissociation effective du troisième objet. |
| C | Sauvegarde ODL, réouverture, liaisons par objet, calque et groupe, renommage/Undo du groupe et conservation de BrowserFolderSlots. |
| D | Réutilisation de la preuve exacte du catalogue, refus d'une preuve absente ou d'un guide différent, liste des fichiers effectivement attendus pour AMS2 et LMU. |

A, C et D réussis lors de la première recette. B a révélé que l'ancien historique affine élargissait la sélection explicite après Undo/Redo ; correction puis réussite du seul contrôle B. Compilation Release finale sans erreur, avec 24 avertissements historiques Studio3D/tests (aucun avertissement de la candidate). Dernière compilation 20,99 s ; premier lancement des quatre contrôles 3 s et nouvelle exécution ciblée de B 2 s. Les contrôles précédents du glisser-déposer n'ont pas été relancés.

## Recette utilisateur

Vérifier la chaîne dans le panneau, la transformation commune par les poignées et la fluidité de l'édition réelle. Vérifier le nouveau récapitulatif et l'installation réelle dans AMS2 et LMU. Le test D porte sur les règles de précontrôle et les noms attendus ; il ne constitue pas un essai d'installation dans les simulateurs. Les contrôles graphiques natifs et les jeux restent en recette utilisateur.
