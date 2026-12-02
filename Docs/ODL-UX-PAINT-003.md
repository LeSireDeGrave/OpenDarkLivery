# Peinture raster du Studio

La barre verticale du Studio propose le pinceau, l’aérographe, l’estompe, la gomme, le pot de peinture et le dégradé raster. Le bandeau contextuel réunit les couleurs, le mode de peinture et les réglages propres à l’outil. Le cercle du pointeur représente le diamètre sur la texture au zoom courant. Un événement de stylet avec pression adapte le rayon et le débit.

Tracez sur un **calque raster** sélectionné ou commencez à peindre pour que le Studio en crée un. **+ Raster** permet d’ajouter un calque indépendant. L’inspecteur du calque règle l’opacité, la fusion, le masque et la contribution à l’export. **Masquer par la sélection** retient la sélection comme masque éditable du calque. Retirer le masque retrouve la peinture qui existe dessous. L’œil et le verrou restent dans la hiérarchie de calques.

## Sélection et couverture UV

- **Sélections raster** dans la barre verticale ouvre les sélections rectangulaire et elliptique, les deux lassos, la baguette magique, la sélection par couleur et la sélection d’îlot UV. Le lasso polygonal se ferme avec **Entrée** ou un double-clic. Le bandeau contient le mode de combinaison et les commandes de contour. **Maj** ajoute, **Alt** soustrait et **Maj+Alt** intersecte.
- **Libre** permet de peindre sur tout l’atlas. **Sélection** limite chaque opération aux pixels sélectionnés, avec alpha progressif si le contour est adouci. **UV uniquement** nécessite une couverture vérifiée.
- La couverture UV peut provenir d’un OBJ associé avec UV confirmés, d’un masque de carrosserie explicite du template pris en charge, ou d’un PNG aligné associé volontairement comme couverture vérifiée. Pour ce dernier, choisissez **Ressources et aperçu 3D → Ressources UV → Associer un masque de couverture UV vérifié…**. Le blanc indique la couverture et le noir ou la transparence indique l’extérieur. L’association est liée à l’empreinte du guide.
- Avec un OBJ confirmé, le clic sélectionne un îlot selon ses triangles UV. Un nom de pièce est affiché quand une zone du projet associe explicitement ce nom à la surface du modèle. Avec un masque de couverture, le clic sélectionne une composante connexe.
- Le **débordement UV à l’export** se règle dans **Ressources UV**, de 0 à 32 px de sortie. Il étend les pixels des bords vérifiés dans les espaces hors îlots. Le tampon respecte les protections et les autres îlots. La valeur 0 est le défaut. Le correctif BC3 d’AMS2 conserve le masque et les règles existantes de remplacement des blocs.

## Compatibilité des projets

Les archives ODL existantes s’ouvrent sans conversion manuelle. Les réglages de peinture sont facultatifs. Une archive enregistrée avec des calques raster ou un masque de couverture intégré utilise le schéma **ODL V4**. La résolution et le mode de fusion sont enregistrés par calque. Les pixels RGBA des tuiles non vides et les masques utilisent le stockage des ressources d’image incorporées. Le schéma V4 reste également celui des projets avec template multicouche ou peinture de base vérifiée.

Les tuiles ont une taille maximale de 256 × 256 px. Le geste d’édition modifie les tuiles touchées et garde les états avant et après de ces tuiles dans une seule entrée d’historique. La résolution suit l’atlas, avec la grille de sortie du profil lorsqu’il utilise une dimension supérieure à 4 096 px, jusqu’à 4 096 × 6 144 px dans les profils actuels.
