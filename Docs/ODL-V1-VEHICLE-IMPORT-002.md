# ODL-V1-VEHICLE-IMPORT-002 — local011

## Décision du 20 décembre 2026

**GO pour recette locale. NO-GO pour clôture intégrale du lot et qualification V1.** Base local010 au commit `80bd2417e11ea6c22fbba8c438672c9d4401106c`. Avalonia 12.2.2 et Skia 12.2.2.1-odg.1. Raccourci officiel vérifié, 777 dossiers accessibles par jonction. Retour arrière disponible dans la sauvegarde Application.pre-20261220-141246025. Aucun checkpoint publié.

## Recette ciblée

| Cas | Observation |
| --- | --- |
| Peugeot 106 Rallye | Contours, rayon 3D sur une surface visible, îlot 1 et retour de surbrillance sur 391 triangles. Masque non vide, décor synchronisé et archive relue. |
| Mercedes AMG GT3 Red Bull | Décors sur les matériaux 16 et 25 en 1024² et 4096². Archive secondaire relue. GLB réimporté et ouvert en Studio. Maillages et nœuds identiques, bloc binaire d’origine conservé, seuls ces deux matériaux modifiés. |
| Texture de contrôle | 1024 × 512 conservés. Le décodeur Pillow retrouve les mêmes pixels RGBA dans le DDS et le PNG des trois imports, alpha de 128 à 255 sur le rectangle. |
| Corvette du catalogue AC | Modification, synchronisation, relecture DDS et ouverture depuis le raccourci. Export supplémentaire via le moteur installé et son profil BGRA8, 2048², 2 115 592 texels changés, aucun des 2 078 712 texels protégés modifié. |
| Profils | Deux associations incomplètes LMU et AMS2 bloquées dans le dialogue. Aucune des trois fiches personnelles locales ne fournit une association avec identifiant, gabarit et destination renseignés. Export simultané non démontré. |
| Cas synthétiques | Arête commune, intersection partielle, OBJ avec options MTL, accesseur sparse et refus explicite de Draco, meshopt et BasisU. |

La première capture du dialogue a échoué au seuil de largeur de l’outil. Le dialogue élargi a passé le contrôle, y compris les deux cibles désactivées. Aucune campagne exhaustive.

## Portée et limites

Le guide [Véhicules personnels](ODL-V1-VEHICLE-IMPORT-001.md) détaille les commandes. Dans Preparation/ODG-Reprise, StudioProduct/vehicle_uv.py et PersonalModel.cs produisent et lisent les atlas. IslandMap.cs, StudioDocument.cs, StudioPane.cs, StudioLibrary.cs et Runtime/Parc-local/view.js gèrent sélection, caméra, masques, variantes, bibliothèque et sorties. Le manifeste suit le script. Core/LiveryProject.cs et MainWindow.axaml.cs conservent les réglages et ateliers associés. MainWindow.ArtworkViews.cs et MainWindow.CreationReference.cs règlent la visibilité. Contrôles dans StudioProof.cs et Qualification/V1-2D/vehicle_import002.py.

- Les recouvrements sont détectés sur les centres de texels. Des intersections subpixel peuvent échapper au diagnostic. Une orientation inversée ne prouve aucune intention. Les deux voitures importées présentent des ambiguïtés.
- Le test de sélection utilise le même rayon que le clic 3D. Le parcours manuel complet par rectangle, les changements de caméra entre ateliers, l’annulation de toutes les opérations et les combinaisons de thèmes restent à valider. Le masque est vérifié pour sa présence, sans comparaison exhaustive des bords.
- Le GLB a été contrôlé sur deux matériaux. Les scènes animées, tous les modes de compression DDS, mipmaps, canaux et tailles jusqu’à 8192 × 4096 ne sont pas qualifiés. Les dépendances de modèles restent locales.
- Le profil Studio AC a produit un fichier. Il reste à qualifier un export personnel de bout en bout via le sélecteur de jeux, puis deux profils compatibles simultanés. Aucun essai en jeu pour AC, ACR, EVO, AMS2, LMU ou PMR. iRacing reste suspendu.

## Temps mesurés

Heure de Paris. Début de tâche attesté à 13 h 56 min 24,444 s. Première compilation observée à 14 h 02 min 46 s. Cette fenêtre initiale de développement inclut le diagnostic. Les corrections suivantes alternent avec la recette, leur durée nette n’est pas instrumentée. Compilation Release finale de 8,63 s selon MSBuild, zéro erreur et zéro avertissement. Recette ciblée observée de 14 h 03 min 28,184 s à 14 h 15 min 09,604 s, soit 11 min 41,420 s écoulées incluant corrections, compilations et installation. La durée nette des seuls tests reste inconnue. GLOBAL-AI-TIME-001 conserve séparément les intervalles attestés et l’intervention ouverte dans les exports locaux v1.
