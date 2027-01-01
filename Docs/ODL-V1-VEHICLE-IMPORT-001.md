# Véhicules personnels et associations multisimulateurs

## Configurer les destinations avec local012

Dans la fiche du modèle personnel, cochez un ou plusieurs simulateurs. Recherchez le véhicule par nom ou identifiant et sélectionnez sa ligne. La mention **UV** indique une référence à comparer. Vérifiez le modèle 3D retenu pour ce jeu, cliquez sur **Vérifier les UV**, choisissez le dossier de sortie et enregistrez. Répétez pour chaque variante.

Dans **Exporter la livrée**, **Configurer** ouvre la fiche du jeu visé. **Configurer les simulateurs** donne accès à toutes les associations. Si nécessaire, ouvrez le matériau indiqué ou sa variante avant de réessayer. Une cible grisée ne peut pas être exportée. Pour exporter uniquement vers les destinations cochées, décochez **Texture générique**. Le résultat indique les fichiers créés ou les refus. Voir le [bilan local012](ODL-V1-VEHICLE-IMPORT-002A.md).

## Guide local011 — 20 décembre 2026

Après import, ouvrez le modèle puis **Îlots UV**. Les contours sont affichés par défaut. Choisissez la vue, la couleur, le trait et l’opacité. Utilisez les commandes de zoom de l’atelier. Les réglages du guide ne sont pas imprimés sur la texture.

- Maintenez **Alt** et cliquez en 3D ou tracez un rectangle en 2D. Ajoutez **Ctrl** pour ajouter ou retirer des îlots. Le panneau permet de renommer, inverser, masquer, isoler ou restaurer. Le surlignage orange identifie la sélection.
- Pour limiter la décoration, sélectionnez les îlots puis activez le confinement. Affichez les recouvrements avant de peindre. Deux surfaces qui utilisent les mêmes texels recevront le même dessin à cet endroit.
- Dans **Matériau et UV**, recherchez une surface, vérifiez son canal, attribuez une catégorie et ouvrez son atelier. Chaque matériau conserve son décor. Gardez les onglets ouverts jusqu’à la sauvegarde ODL. Conservez le modèle dans la bibliothèque pour la réouverture.
- Dessinez au-dessus du calque verrouillé d’origine. Masquez-le pour travailler sur un fond vierge. Pour revoir l’original, réaffichez ce calque et masquez les décorations. Les zones protégées conservent leur aspect initial.
- Dans **Exporter la livrée**, cochez les matériaux, choisissez PNG, DDS ou GLB et un nouveau nom. Pour les jeux, complétez la fiche, le gabarit, le matériau, le format et la destination. Corrigez les indications sous les options grisées. Vérifiez le bilan par destination. Aucune installation automatique en jeu.

Voir le [bilan local011](ODL-V1-VEHICLE-IMPORT-002.md) pour les limites de qualification. Les sections suivantes décrivent aussi le fonctionnement initial de local010.

## Importer et décorer

Ouvrir **Modèles 3D → Importer des véhicules**. Sélectionner un ou plusieurs GLB, glTF ou OBJ. **Dossier…** parcourt également les sous-dossiers. Conserver les dépendances à côté du fichier ou sous son dossier. Une référence vers un emplacement extérieur doit être regroupée avec le modèle avant import.

Les modèles sont traités l’un après l’autre. Le bilan distingue doublons, avertissements et échecs. Annuler arrête le traitement et conserve les entrées terminées. En cas de doublon, ignorer réutilise la fiche, variante crée une autre identité. La mise à jour conserve une sauvegarde ou une révision distincte si les ressources ont changé.

L’import crée une entrée personnelle. Ouvrir la fiche pour corriger les noms proposés. **Ajouter à la bibliothèque de véhicules** dans le Studio complète cette même entrée. Aucune case cochée conserve le véhicule dans **Modèles libres / Hors simulateur**. La fiche permet de régénérer la vignette.

Dans **Partagé**, dessiner sur **Décoration**. La livrée d’origine est verrouillée. Le bouton **UV** masque le guide et le curseur règle son opacité. **Matériau et UV** indique les canaux, les surfaces sans le canal sélectionné et les éventuelles superpositions détectées. Ouvrir un autre matériau crée un atelier distinct. Une surface classée protégée demande une autorisation explicite. Le masque limite le rendu aux triangles de ce matériau. Le guide technique ne fait pas partie de la texture exportée.

Le gabarit provient des triangles et du canal de couleur du modèle. La transformation de la texture est prise en compte. Aucun dépliage automatique. Sans UV utilisables, conserver le modèle pour observation ou préparer une copie avec UV dans un éditeur 3D puis l’importer séparément.

## Associer plusieurs jeux

Dans **Fiche véhicule · simulateurs**, cocher les jeux souhaités. Les profils proposés viennent du catalogue actif. iRacing reste suspendu. Pour chaque jeu, définir l’identifiant interne, le modèle, le matériau, le gabarit et, si nécessaire, la texture PNG, le profil, le format et le dossier de sortie. **Utiliser les ressources du matériau** renseigne le guide extrait. Les chemins externes doivent rester accessibles. Enregistrer et rouvrir par **Tous les catalogues** en sélectionnant le jeu. Décocher retire l’association sans supprimer le fichier source.

Les états distinguent absence d’association, association sans vérification, configuration technique partielle et vérification en jeu déclarée par l’utilisateur avec référence. Une déclaration concerne la configuration enregistrée. Elle ne constitue pas un résultat de qualification automatique.

**Exporter…** propose PNG, DDS ou GLB pour le matériau courant. Les destinations par jeu sont sélectionnables ensemble si le profil permet l’export et que les ressources correspondent. Le contrôle final du profil peut refuser une sortie si les cartes ou métadonnées requises manquent. Chaque sortie de jeu est placée dans un nouveau sous-dossier. Aucune installation automatique dans un simulateur.

## Stockage et diagnostic

Le parc actif est relié au dossier externe `E:\OpenDarkLivery\StudioData\vehicles`. Les imports sont conservés dans le dossier voisin `Modeles`. Les anciennes fiches du profil restent consultables. Sauvegarder ces deux dossiers ainsi que le profil et les projets. Les preuves de recette emploient un profil séparé.

Auparavant le Studio utilisait une image transparente comme guide en l’absence de PNG personnel. Il détectait seulement la présence de TEXCOORD_0 et superposait le dessin sur toutes les surfaces avec UV. Le traitement embarqué `vehicle_uv.py` produit désormais les guides, masques et métadonnées. Le rendu WebView2 cible le matériau sélectionné. Les autres espaces sont préparés à la demande.

## Recette Windows local010 du 20 décembre 2026

| Contrôle | Observation |
| --- | --- |
| Peugeot 106 Rallye | 26 matériaux, carclr, guide 2048², décoration visible en 2D et 3D |
| Mercedes AMG GT3 Red Bull | 34 matériaux, livrée 4096² conservée, décoration visible en 2D et 3D |
| Persistance | Deux associations puis retour libre, variante distincte, relecture ODL en mémoire et réouverture des deux modèles après redémarrage du processus |
| Export | PNG et GLB produits sur les deux véhicules. Structure des GLB relue. DDS personnel non qualifié sur ce lot |
| Lot | Trois GLB, trois fiches et trois vignettes dans un profil de contrôle |
| Autres entrées | Surface glTF sans UV ouverte en observation. Extraction OBJ simple et glTF à tampon externe avec TEXCOORD_1 vérifiée sur données synthétiques |
| Parc antérieur | 777 dossiers accessibles. Ouverture et synchronisation ciblées sur le profil Corvette AC 2014 depuis le raccourci officiel |

Limites connues de cette candidate. Le masque travaille par matériau, sans sélection individuelle de tous les îlots. La détection des recouvrements repère les triangles UV coïncidents et ne garantit pas la détection des intersections partielles. Les sorties restent sur le canevas carré du Studio. Pour les textures rectangulaires, vérifier les proportions avant diffusion. L’import OBJ couvre les faces polygonales, normales, coordonnées et matériaux diffus simples. Les options MTL complexes, les accesseurs sparse et les compressions de maillage ne sont pas qualifiés. Un GLB personnalisé modifie le matériau courant. Les autres ateliers ne sont pas fusionnés automatiquement.

Les essais ont utilisé les composants réels du Studio et des parcours automatisés. Les interactions de toutes les boîtes de dialogue, les exports simultanés par jeu et le rendu dans les six simulateurs restent à qualifier. Aucune compatibilité en jeu ne découle de ces captures.

## Reproduction du checkpoint privé

Le tag `v1.0.0-rc.2-local010` identifie les sources de recette. Le binaire installé a été compilé depuis le répertoire de travail sur la base `9f08174` avant le commit du lot. Sa version intégrée conserve ce SHA de base.

Conserver les [dépendances verrouillées](../Preparation/ODG-Reprise/DEPENDANCES.md) et le [runtime Studio](ODL-AVALONIA-12.2.2-FINALISATION-002.md). Le traitement UV utilise Python 3.12.14, NumPy 2.3.5 et Pillow 12.3.0 dans l’installation vérifiée. Le projet déploie `vehicle_uv.py` et le rendu `Parc-local/view.js`. Les preuves automatisées de `StudioProof.cs` utilisent un profil isolé avec `ODL_007C_PROOF`, puis `ODL_VEHICLE_PROBE` pour un fichier ou `ODL_VEHICLE_BATCH` pour plusieurs chemins séparés par `|`. Les modèles, textures, captures et sorties de recette restent locaux.
