# ODL-V1-SYMMETRY-MULTIAXIS-001 — PC Gaming

**GO INSTALLATION — RECETTE UTILISATEUR EN ATTENTE**

Sources locales de local024 conservées sur le checkpoint 7e29affd18251d9e0f0cbab2e5a9af030212a7bd. Avalonia 12.2.2. Compilation Release isolée finale sans avertissement ni erreur.

## Cause et correction

Dans local024, la conversion d’un guide retirait la symétrie du guide précédent. Le menu prenait le premier guide encore doté de cette propriété. La validation du document refusait aussi un deuxième axe. Les clones n’enregistraient que la géométrie de référence. Le fichier Lancia retrouvé ne contenait aucun guide enregistré, ce qui empêche de reconstituer les coordonnées exactes du geste initial.

Les guides horizontaux, verticaux et inclinés sont gérés dans **Affichage → Axes de symétrie** et par clic droit sur le guide. L’axe actif est doré, les autres rouges. Les objets ont priorité sous la souris. Alt permet de viser un guide superposé. L’axe unique est proposé directement. Avec plusieurs axes sans choix actif, la liaison attend une sélection explicite.

Les menus du canevas et des Calques partagent les choix d’axe, d’orientation et de liaison. Le survol affiche une copie translucide et signale une sortie du gabarit. Échap annule. Le placement manuel permet de viser une zone UV puis d’ajuster la copie avec les transformations existantes.

## Moteur et persistance

Réutilisation de WorkspaceGuide, ReflectionAxis, GuideDuplication, LinkedCloneShape, LinkedCloneService et de l’historique. GuideAxes regroupe les changements de géométrie et de liaison. Les champs supplémentaires du format actuel enregistrent l’angle, l’état actif et la référence individuelle du clone. Les anciennes copies sans identifiant conservent leur géométrie. Le changement d’axe actif ne déplace aucune copie.

Conserver le placement garde la géométrie précédente et l’identifiant. Actualiser applique la nouvelle géométrie avec les corrections locales. La suppression permet de figer la géométrie sans identifiant ou de dissocier les copies. Les guides restent dans le document de l’atelier. L’axe incliné concerne la duplication d’objets. La peinture symétrique conserve ses deux orientations historiques.

## Trois scénarios ciblés

| Scénario | Résultat et niveau de preuve |
|---|---|
| A · Assetto Corsa Rally | Sur une copie de PX Rally Legends Motörhead Lancia Delta S4, deux axes verticaux recréés. Calques supérieurs masqués pour dégager l’éclair recouvert par une aile. Clic droit, aperçu sans historique, sélection de Flancs à 541,867 mm, copie liée du groupe Éclair et sa patine et stabilité après activation de l’autre axe vérifiés. Miroir et orientation identique indépendants contrôlés par les commandes du menu. Déplacement et rotation à la souris avec fond paramétrique réussis. |
| B · Document témoin | Contrôle du moteur sur deux verticales et une oblique à 45°. Références distinctes, nom, verrouillage, masquage, suivi, conservation et actualisation, corrections, réinitialisation, gel, dissociation, annulation et rétablissement vérifiés. Écriture et relecture ODL en mémoire avec ancien clone sans identifiant réussies. Les dialogues de gestion n’ont pas tous été parcourus à la souris. |
| C · Mercedes Paul Bracq personnelle associée à LMU | Menu UV, survol, Échap, choix direct sur le dessin et placement manuel lié vérifiés par gestes. Après validation, la texture a changé et le Studio a reçu les deux envois. Séparation entre matériaux non vérifiée faute de plusieurs atlas sur ce modèle. |

Une référence ACR et un modèle personnel distinct contrôlés sur ces fonctions, aucun échec résiduel constaté. Zéro référence catalogue testée pour LMU, AMS2, AC EVO, AC 2014 et PMR. Les autres véhicules restent hors campagne. Aucune validation en jeu ni nouvelle campagne d’export. Aucune garantie de correspondance entre îlots UV différents.

## Installation et suivi

Version effective **1.0.0-rc.2.local025** lancée depuis le raccourci officiel du Bureau, fenêtre réactive. Icône et profil partagé conservés. Retour par `E:\OpenDarkLivery\Installations\1.0.0-rc.2.local025\Retour local024.lnk`. Jonction vers le stockage indépendant vérifiée, 777 dossiers accessibles. Volume logique de l’application avec icône hors jonction et profil de 1 046 861 113 octets. Temporaires du lot nettoyés.

GLOBAL-AI-TIME-001 incomplet faute de début et fin d’intervention attestés par une intégration. Temps cumulé, durée sans chevauchement et coût non estimés.

ODG et ODV conservent leurs guides horizontaux et verticaux. Le choix explicite, l’orientation libre, le survol sans historique et la référence individuelle des clones sont les évolutions à envisager en commun. Aucun changement dans ces applications. Aucun commit, push ou publication.

## Correctif local025-fix1 — validation du choix d’axe

Dans local025, le clic actualisait l’axe local, le libellé et l’aperçu en laissant le menu ouvert. Il fallait rejoindre manuellement « Liaison ». La création d’un axe ne transmettait pas le nouveau guide à la commande en cours.

Dans MainWindow.AxisMenu.cs et MainWindow.AxisCommands.cs, le clic, Entrée et la création reprennent désormais le même choix de copie que la sélection sur le dessin, après fermeture du menu initial. La sélection, le guide et l’orientation sont conservés. Une garde empêche toute double validation. Présentation et moteur inchangés.

Contrôle natif sur une copie de Paul Bracq avec un rectangle et deux axes. Axe préactivé, clic sur chacun des deux axes, Entrée, Échap, sélection sur le dessin et création d’un troisième axe vérifiés. Les trois orientations et les deux types de copie ont été exercés. Une seule copie par validation, aucune au survol ou à l’annulation. Le contrôle a été repris sans maintien forcé de l’atelier au premier plan, qui gênait les clics sur le dialogue de création.

Release 1.0.0-rc.2.local025-fix1 installée et lancée par le raccourci officiel sur le PC Gaming. Fenêtre réactive, local025 en secours, profil partagé et jonction vers les 777 dossiers préservés. Temporaires nettoyés. GLOBAL-AI-TIME-001 incomplet faute de bornes attestées, sans estimation.

## local025-fix2 — Protection des décorations initiales

L’atelier et le Studio appliquent les cadenas existants aux calques de décoration peuplés et à leurs objets à la création. La texture d’origine des modèles personnels était auparavant créée sans verrou. Un calque reste disponible pour dessiner. La réouverture ne réapplique aucune règle. Les protections techniques restent distinctes.

Les contrôles d’édition empêchaient aussi la sélection et certaines duplications. Les copies sont désormais déverrouillées jusque dans les groupes et rejoignent un calque modifiable si nécessaire. Pour ODG et ODV, comparaison en lecture seule effectuée. Reporter la séparation entre copie et édition dans LinkedCloneService, le déverrouillage récursif dans GroupingService et ObjectClipboard et la destination modifiable avec son historique.

Contrôle unique sur le modèle personnel Mercedes AMG GT3 Evo Paul Bracq. Sélection, glisser bloqué, clic sur le cadenas et glisser libre vérifiés dans la fenêtre native. Contrôles par les services de la même session pour le nouvel objet, le collage, la duplication, Annuler/Rétablir, les symétries indépendante et liée sur sélection multiple avec groupe, les maîtres inchangés et la relecture des verrous du fichier ODL. Aucune campagne par simulateur ni contrôle visuel des exports.

Release 1.0.0-rc.2.local025-fix2 sous Avalonia 12.2.2 installée et lancée sur le PC Gaming. Fenêtre réactive, profil partagé, icône et 777 dossiers vérifiés. Secours fix1. Checkpoint privé unique local024, local025 et correctifs puis nettoyage des anciennes versions après recette et autorisation. GLOBAL-AI-TIME-001 incomplet faute de bornes attestées.
