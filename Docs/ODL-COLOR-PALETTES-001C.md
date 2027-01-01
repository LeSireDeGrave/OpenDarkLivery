# Couleurs et palettes · V1-005

Candidate Windows x64 **1.0.0-rc.2.local007**, construite le 20 décembre 2026 à partir de local006. Recette utilisateur ouverte. Le raccourci Bureau **OpenDarkLivery - Recette** a lancé [le nouvel exécutable](../artifacts/V1-002/local007/OpenDarkLivery.Candidate.exe) en profil isolé. Compilation Release sans erreur ni avertissement. Les empreintes de la DLL rc.1, de son raccourci et de la DLL local006 sont inchangées. Aucun commit ni envoi.

## Utilisation

Dans l’atelier, ouvrir **Couleurs et palettes**. Les flèches déplacent chaque section. Le volet conserve la disposition du système d’ancrage existant. Les préférences du panneau sont dans `palette-view.json`. Le sélecteur visuel s’ouvre par la pastille à droite du code HEX. L’échantillon précédent restaure la teinte antérieure. La pipette mémorise le composite et laisse la sélection intacte. Utiliser **Appliquer** ou cliquer sur une nuance pour modifier la cible active.

Les cartes présentent quatre palettes par page, avec recherche sur le nom et la catégorie. La palette active affiche 48 nuances par page. Utiliser le clic droit pour épingler une couleur récente, choisir des couleurs du document ou éditer une nuance. Faire glisser une nuance vers une autre de la même page pour la déplacer. **Liste HEX** conserve l’éditeur par lots et l’export de collection. La suppression d’une palette ne touche pas aux objets.

Dans **Extraction**, ouvrir un fichier, déposer une image ou utiliser la sélection du document ou de la bibliothèque. Les proportions correspondent aux populations du quantificateur, hors pixels entièrement transparents. Décocher les nuances à exclure. Dans **Harmonies**, le losange verrouille une nuance. L’enregistrement est volontaire.

## Échange et fonctionnement

Le magasin `personal-palettes.json` et les exports utilisent un objet JSON avec `Version` 2 et un tableau `Palettes`. Chaque entrée contient `Id` (GUID sans tirets), `Name`, `Category`, `Favorite`, `Colors`, `ShadeNames` et `ShadeIds`. Les trois tableaux de nuances suivent le même ordre. Les codes sont #RRGGBB ou #AARRGGBB. La lecture v1 complète les métadonnées manquantes, persistées à la prochaine écriture. L’import propose une seule décision pour les homonymes. La validation précède le remplacement atomique de la collection. Les projets conservent leurs couleurs par valeur, sans liaison ni changement de format ODL.

Les commandes emploient les moteurs partagés du sélecteur, du rendu composite, de quantification, de lecture DDS, de l’historique et des matériaux. Le cercle conserve le modèle TSV existant. Les traitements d’extraction obsolètes sont annulés. Les miniatures utilisent le cache existant. La section personnelle fermée diffère la lecture. La pagination borne les contrôles visuels, la collection JSON reste lue en entier à l’ouverture. Aucun chargement de modèle demandé par le panneau.

## Contrôles Windows ciblés

| Parcours | Constat |
| --- | --- |
| A | Création, ajout, modification, déplacement, favori, export puis import avec conservation et remplacement, noms, ordre, alpha, identifiants et lecture après redémarrage. Archive invalide refusée sans perte. Import v1 contrôlé. |
| B | Valeur initiale 8. Témoin synthétique de 240 × 180 pixels recréé pour le test, 12 aplats exacts sur 12 en 89 ms. Alpha 128 conservé et pixel transparent exclu. DDS AC lu et réduit à 8 nuances en 149 ms, sans écriture sur la source. |
| C | Six propositions générées. Pour #AE233D, complémentaire #23AE94 et triade #AE233D, #3DAE23, #233DAE. Nouvelle proposition enregistrée après variation de la couleur. |
| D | Composite de l’image #6A3655, mémorisé sans doublon avec et sans sélection, réutilisé sur un rectangle. |
| E | Brillant conservé lors du changement de couleur, annulation et rétablissement, passage au mat puis sauvegarde et réouverture avec couleur et finition conservées. |
| F | Atelier 2D vierge et Studio partagé sur Corvette C7 Stingray. Clic de nuance déclenché par événement Avalonia. La texture passe de 2 à 3, la révision des cartes reste à 1. |

Mesures ponctuelles de la dernière exécution, sans comparaison statistique. Application 2D 13 ms. Sélection et application Studio 17 ms. Mise à jour de texture Studio 329 ms. Ces mesures ne couvrent pas le chargement du modèle.

[Résultats 2D](../artifacts/V1-002/proof007-final/pal-create.json) · [Studio](../artifacts/V1-002/proof007-final/pal-studio.json) · [Import et DDS](../artifacts/V1-002/proof007-final/pal-extra.json) · [Journal](../artifacts/V1-002/proof007-final/progression.txt)

[Vue du panneau](../artifacts/V1-002/proof007-final/panel.png) · [Extraction](../artifacts/V1-002/proof007-final/extraction.png) · [Cercle](../artifacts/V1-002/proof007-final/wheel.png) · [Studio](../artifacts/V1-002/proof007-final/studio-palette.png)

## Portée de la qualification

Échantillon véhicule limité à un modèle Studio AC 2014, testé avec succès, zéro échec et zéro modèle bloqué dans cet échantillon. Une texture Audi AC a servi d’entrée DDS uniquement. Le projet graphique sans véhicule a réussi indépendamment. Le nombre total de véhicules éligibles n’a pas été recensé pour ce lot.

| Profil | Véhicules testés dans ODL | Qualification dans le jeu |
| --- | ---: | --- |
| Assetto Corsa 2014 | 1 | Non effectuée |
| Le Mans Ultimate | 0 | Reportée au jalon V1 |
| Automobilista 2 | 0 | Reportée au jalon V1 |
| Assetto Corsa Rally | 0 | Reportée au jalon V1 |
| Assetto Corsa EVO | 0 | Reportée au jalon V1 |
| Project Motor Racing | 0 | Reportée au jalon V1 |
| Modèles personnels | 0 | Hors échantillon |

Les parcours sont automatisés en fenêtre réelle par les modes pal-create, pal-studio et pal-extra. Ils sollicitent aussi directement les composants. Les gestes physiques de glisser-déposer, le presse-papiers, les verrouillages, les curseurs, tous les thèmes, les très grandes bibliothèques et la restauration de chaque préférence restent à vérifier en recette. Le témoin historique original n’a pas été utilisé. Les fichiers V6 et V7 n’ont pas été rejoués dans ce lot. Les essais ne valent pas qualification globale des matériaux, des éclairages ou des jeux. Les lots suivants restent séparés.

[Suivi GLOBAL-AI-TIME-001 JSON](../artifacts/V1-002/proof007-final/ai-time-v1.json) · [CSV](../artifacts/V1-002/proof007-final/ai-time-v1.csv). Intervention ouverte, fin et durées non attestées laissées vides.
