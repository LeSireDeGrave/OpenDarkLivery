# ODL-V1-CHECKPOINT-005 · Bibliothèque graphique

Le checkpoint 005 conserve la Release 2D incluant ODL-ASSETS-LIBRARY-001C. La DLL Windows x64 installée et contrôlée au démarrage porte le SHA-256 `89A75C1299649CD1B3142553D505839467E3EF58F906DF52B31F71B5BE4AD9D9`. Les sources du lot ont été rapprochées des empreintes de compilation du PDB correspondant. Le retour arrière local conserve les sept fichiers remplacés et le manifeste de 144 chemins vérifiés.

Dans un atelier, **Affichage → Panneaux → Bibliothèque** ouvre les ressources graphiques. La bibliothèque de l’accueil répertorie les projets. Une ressource graphique peut être importée, créée à partir d’une sélection, recherchée par nom ou étiquette, marquée comme favorite et exportée dans une collection locale.

Le dépôt se fait au centre de l’aperçu sous le pointeur. Le bouton **Insérer** place la même ressource au centre de la page. Les deux parcours conservent les dimensions et la structure éditable, sans insérer le libellé de la fiche. Échap annule le geste. Un dépôt réussi constitue une opération Annuler/Rétablir.

Le format de sélection plafonne à 50 Mio de JSON. L’encodage Base64 donne un contrôle préalable de 37,5 Mio de pixels RGBA distincts. La géométrie et les métadonnées occupent aussi une partie du budget JSON.

Le propriétaire a validé le glisser-déposer sur la ressource d’essai. Les 39 contrôles ciblés déjà exécutés couvrent notamment les zooms de 50 %, 100 % et 250 %, le déplacement du canevas, la mise à l’échelle simulée à 125 % et la réouverture d’un groupe éditable en V6. Les cas propres à la bibliothèque sont dans `PersonalLibraryTests`. Ils génèrent leurs ressources graphiques de test et utilisent le dossier de qualification isolé indiqué par `ODL_REPRISE_OUTPUT_BASE`.
