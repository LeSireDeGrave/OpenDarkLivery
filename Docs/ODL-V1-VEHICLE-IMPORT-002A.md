# ODL-V1-VEHICLE-IMPORT-002A — local012

## Verdict du 20 décembre 2026

**GO pour recette locale. Export simultané vers deux simulateurs non qualifié.** Les 129 maillages AC repris dans les cinq autres bibliothèques sont des aperçus locaux. Leur atlas partagé ne documente pas les UV des jeux cibles. Aucun second profil indépendant vérifiable trouvé pour le modèle contrôlé. Aucun essai en jeu.

## Associations et export

La fiche recherche par nom, identifiant et catégorie, avec classement des correspondances et cent premiers résultats. Le catalogue du jeu est rapproché du registre Studio par identifiant. Chaque association conserve sa propre référence et ses paramètres dans la fiche personnelle. Les formats et dimensions connus restent informatifs sans atlas de référence. Les fiches historiques restent lisibles. Rattacher leurs destinations au catalogue pour activer le contrôle.

Le moteur vérifie l’identité du profil, ses fichiers, la résolution et le canal, puis compare les triangles dans leur ordre, les positions, les UV après transformation, le mode de répétition et la hiérarchie. Cette vérification conservatrice peut refuser un maillage réordonné ou une scène renommée. Un intitulé ou un PNG identique ne suffit pas. Le moteur Studio réapplique les protections du profil, produit son DDS et vérifie les zones protégées. Les sorties sélectionnées sont traitées successivement dans des répertoires distincts, avec résultat par cible. Aucune installation de livrée dans un jeu.

Composants modifiés dans Preparation/ODG-Reprise — Services/LiveryGameProfiles.cs et StudioProduct/VehicleChoice.cs, PersonalModel.cs, StudioLibrary.cs, vehicle_uv.py et StudioProof.cs.

## Contrôles ciblés

- Corvette C7 Stingray importée à partir du maillage du catalogue AC. Association enregistrée et relue, variante ouverte, export EXT_skin.dds de 16 777 344 octets. Relecture indépendante en 2048 × 2048, couleur modifiée et alpha identique à la base.
- Copie temporaire avec décalage de 0,02 en U et géométrie inchangée refusée par le comparateur.
- Requête rectangulaire sur 39 îlots, annulation et rétablissement du dessin, changement de matériau, relecture ODL en mémoire de la sélection et du décor du second atelier. Première fermeture de recette bloquée par la demande de sauvegarde du second onglet. Après correction du contrôle, sortie normale des deux ateliers.
- Les contrôles utilisent les composants de la fiche et du Studio. Le parcours complet à la souris de la commande **Configurer** reste à valider.
- Release finale en 10,46 s, zéro avertissement et zéro erreur. Lancement par le raccourci officiel avec profil de recette isolé, texture et caméra confirmées. Avalonia 12.2.2, 777 dossiers accessibles. Installation parallèle pour préserver la session active, local010 et local011 conservées. Retour possible par le raccourci Retour local011 dans le dossier d’installation local012.

GLOBAL-AI-TIME-001 conserve les mesures locales JSON et CSV sous artifacts/vehicle-import002A. La durée totale reste ouverte faute de fin de tâche attestée.
