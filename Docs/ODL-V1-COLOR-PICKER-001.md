# ODL-V1-COLOR-PICKER-001 — local021

PC Gaming · 21 décembre 2026 · base locale [local020](ODL-V1-PERFORMANCE-001.md)

## Édition

Le double-clic sur la vignette du fond uni ouvre directement la fenêtre de 500 DIP. Elle étend CompactColorPickerControl avec un plan saturation/valeur, une barre de teinte, deux échantillons sur damier et des champs RVB, HSV, HEX et opacité. La saisie à six chiffres conserve l’alpha courant. Huit chiffres utilisent l’ordre AARRGGBB. La palette standard, les favoris de peinture et les couleurs récentes proviennent des services existants.

Le point de dégradé ouvre le même sélecteur. Sa validation revient au dégradé et seule la validation du dégradé engage la modification. La peinture de base conserve son opacité séparée et sa couverture existante.

La pipette suspend le dialogue, utilise la conversion écran vers document et prélève le composite du canvas. Échap revient au brouillon. Une prévisualisation détachée alimente uniquement les scènes de travail. Le regroupement sur 35 ms, l’affinage différé selon le zoom et la file du Studio évitent de recalculer la texture native à chaque événement. Annuler retire le brouillon. Appliquer enregistre le fond sur le même calque en une commande. Aucun changement de schéma, de profil automobile ni de dépendance.

ODG et ODV utilisent également CompactColorPickerControl, ToHsv, QuickPalette et RecentColors. À reporter dans leurs parcours communs après validation ergonomique, la géométrie du sélecteur, les conversions synchronisées avec alpha, le retour de pipette et la transaction unique. Aucun changement dans ces projets.

## Contrôles limités

**A — Réussi.** Double-clic par messages souris Windows sur la vignette du vrai panneau. Capture du client à 100 % sous Windows, 500 × 629 pixels, champ d’opacité et boutons visibles. Les rangées initialement trop serrées ont été corrigées. Saisie HEX invalide refusée, conversion RVB et HSV avec alpha, sélection parmi 96 teintes, Échap en pipette puis prélèvement sur le canvas et retour automatique (#D98391). Le seuil de largeur du script de capture a été adapté à la fenêtre compacte. Seul A a été rejoué après le dernier changement d’espacement.

**B — Réussi.** Un modèle personnel testé sur un, Mercedes-AMG GT3 Evo – Paul Bracq Tribute, sur copie isolée. Remplacement du visuel 2D et texture Studio vérifiée sur GPU sans écart. La rafale de 100 saisies RVB suivie du HEX final a produit une publication Studio. Le temps de saisie programmatique de 1 ms exclut le rendu. Annulation par fermeture avec restauration de l’empreinte initiale et historique inchangé. Validation, une entrée, annulation et rétablissement vérifiés. Double-clic sur un point radial, retour au dégradé et conservation de l’angle. Relecture de #EEDD3377 et #70998811 dans une archive native en mémoire de schéma 11 contenant les deux fonds.

Les preuves figurent sous `E:\OpenDarkLivery\Development\local021`, dans `studio-e\selecteur.png`, `studio-e\mesures.json` et `studio-d\mesures.json`. Le linéaire partage le traitement du point radial. La peinture de base, le linéaire, les autres échelles et les autres thèmes n’ont pas fait l’objet d’un essai séparé. Aucune campagne sur les six simulateurs, les exports ou le reste du catalogue. Aucun verdict en jeu.

**C — Réussi.** Release isolée, zéro erreur et zéro avertissement à la compilation finale. Installation sous `E:\OpenDarkLivery\Installations\1.0.0-rc.2.local021\Application`. Lancement par OpenDarkLivery.lnk, processus 8248 réactif, version produit 1.0.0-rc.2.local021+4dc358457cc6e21708e2455e0ffb6e3f9b343ccb, Avalonia 12.2.2. Icône identique par empreinte. Retour local020.lnk vise l’exécutable précédent. Les arguments et le profil partagé 1.0.0-rc.1\Profil sont identiques. Les deux jonctions pointent sur StudioData\vehicles, 777 dossiers inventoriés de chaque côté. Les fenêtres local020 existantes sont restées ouvertes.

## GLOBAL-AI-TIME-001

Exports JSON et CSV v1 dans `artifacts/color-picker001`. Fenêtre observée de 694,884 s incluant 29,193 s d’installation et de lancement. Durées non additives. Intervention complète et temps agent cumulé non attestés, laissés incomplets.

**GO INSTALLATION — RECETTE UTILISATEUR EN ATTENTE**
