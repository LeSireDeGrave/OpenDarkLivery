# Écuries multisimulateurs · local030-fix1

PC-GAMING, 23 décembre 2026. Release 1.0.0-rc.2.local030-fix1, Avalonia 12.2.2, base 05077eb6238a1d18a1f33a411ef9a32843e22cff. Compilation finale sans erreur ni avertissement. Aucun commit, tag ou envoi.

## Utilisation

Dans **Pilotes et équipes → Écuries**, choisir une équipe personnelle ou créer sa fiche. Ajouter un engagement avec numéro, pilote ou équipage et couleur. Le projet peut rester absent. Associer ensuite un fichier, une variante ou un projet récent ou ouvert. La création passe par l’atelier du véhicule et le premier enregistrement. Pour un projet ouvert déjà enregistré, sauvegarder les modifications avant la production.

Les cases restent sélectionnées pendant le filtrage. **Aucune** puis la case d’en-tête limite la sélection aux résultats. Le double-clic ouvre le projet. Si le fichier est déplacé, utiliser **Associer une livrée**. Les identifiants, affectations et réglages de production sont conservés dans `ecuries-v1.json` à côté des fiches. Le retrait laisse les projets intacts.

**Actualiser l’identité** présente les changements d’équipe, de pilotes, de sponsors et de couleurs liées par engagement. Ces réglages s’appliquent aux aperçus et aux exports de l’écurie. Ils ne réécrivent pas les projets. Les logos et drapeaux personnalisés restent référencés dans la bibliothèque. Les ressources graphiques restent accessibles par les outils existants. Aucune copie automatique de décoration entre véhicules.

L’association vérifie le simulateur, l’identifiant du véhicule, la clé technique résolue, le guide intégré et ses dimensions. Les anciens libellés de classes AC et AMS2 ont nécessité une correction. Le gabarit enregistré dans le catalogue est comparé lorsqu’il existe. Sans cette référence externe, le guide intégré sert de référence pour les contrôles suivants. Cela ne qualifie pas la correspondance avec le véhicule en jeu.

## Recette isolée

Sept engagements, six références de catalogue, deux variantes LMU du projet local030 et cinq projets témoins local027. Les modèles physiques communs aux simulateurs ne sont pas dédupliqués. Aucun modèle personnel dans cet échantillon.

| Profil | Engagements | Comparaison 2D et préflight réussis | Exports relus | Fichiers |
|---|---:|---:|---:|---:|
| Le Mans Ultimate | 2 | 2 | 2 | 4 |
| Automobilista 2 | 1 | 1 | 1 | 1 |
| Assetto Corsa 2014 | 1 | 1 | 1 | 1 |
| Assetto Corsa EVO | 1 | 1 | 1 | 7 |
| Assetto Corsa Rally | 1 | 1 | 1 | 7 |
| Project Motor Racing | 1 | 1 | 1 | 1 |
| Total | 7 | 7 | 7 | 21 |

Pour ces contrôles, aucun échec, blocage ou cas restant dans l’échantillon. Le scénario a créé les fiches et les engagements par le code de qualification, relu les références, filtré sur 07, sélectionné les lignes visibles, ouvert l’actualisation, la comparaison et l’export puis retiré une référence et vérifié la présence du fichier. Modes individuel, rallye et endurance représentés. Chaque export passe par le profil du projet, un dossier inédit et une relecture des fichiers. Les sorties temporaires ont été supprimées après inventaire.

Les parcours manuels de création et de réassociation, la modification effective de l’identité, les conflits et fichiers manquants, le second thème et la compatibilité directe local029 ne sont pas qualifiés. Le rendu 3D nécessite un Studio actif sur le projet associé avec UV confirmés. Aucun rendu 3D, déploiement en simulateur ou essai en jeu réalisé sur ces sept engagements. Aucune qualification globale des 777 dossiers.

## Installation et preuves

Le raccourci du Bureau pointe sur `E:\OpenDarkLivery\Installations\1.0.0-rc.2.local030-fix1\Application`. Le raccourci **Retour local030.lnk** se trouve dans le dossier parent. Les deux versions utilisent la jonction vers les 777 dossiers de `E:\OpenDarkLivery\StudioData\vehicles`. Le profil rc.1 reste la cible du raccourci. SHA-256 de `equipages-v1.json` identique avant et après installation, `891CFB06CC891BBE80E8B453B63A0A29B9548FA87E05205C7AE8E87FCF410592`. La recette a porté sur les binaires Release avant leur déplacement dans le répertoire installé.

Captures Windows, bilan, journal et empreintes des exports sous `E:\OpenDarkLivery\Development\local030-fix1\final`. Le sélecteur commun CompactColorPickerControl réutilise ColorHex comme ODG et ODV. Aucune correction commune à reporter. Validation ergonomique et fonctionnelle finale réservée à l’auteur.
