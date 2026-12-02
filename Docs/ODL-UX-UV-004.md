# Sélection UV et profils de véhicule

Ouvrez **Sélections raster → Sélection d’un îlot UV**. Le survol trace un contour ponctué autour de la surface candidate. Le clic sélectionne la surface. **Maj** ajoute une surface, **Alt** la soustrait et **Maj+Alt** intersecte. Le menu **Sélection raster** permet de désélectionner, d’inverser sur l’atlas entier ou d’inverser dans les surfaces UV connues.

Le Studio peut utiliser trois types de données de sélection. Un maillage associé dont les UV ont été confirmés donne accès à ses îlots. Un masque de couverture vérifié donne accès à ses composantes connexes. Un profil de véhicule rend sélectionnables les zones revues localement et mémorisées. Un nom de pièce issu d’un maillage apparaît quand le projet associe explicitement ce nom à une surface du modèle. En cas de chevauchement ambigu, choisissez le repère nommé dans **Profil UV**.

## Tracer et corriger sur le filaire

Choisissez **Contour assisté** et placez les sommets autour de la zone. Le point avant clic montre l’accroche éventuelle à un trait du guide dans le voisinage immédiat. Désactivez **Accroche au filaire** pour placer librement un sommet. **Retour arrière** retire le dernier sommet et **Entrée** ferme le contour. Affinez ensuite avec les outils de sélection et les opérations d’ajout ou de soustraction.

Dans **Profil UV**, donnez un nom au résultat et mémorisez-le. Une sélection personnalisée se rappelle depuis le panneau. Une zone que vous avez relue peut être confirmée comme îlot, surface peinturable ou protection. Pour corriger une zone mémorisée, rappelez-la, révisez la sélection puis enregistrez-la sous le même nom. Les correspondances entre deux repères sont déclarées depuis ce panneau lorsque leur relation est connue.

## Peindre sur les zones retenues

Le choix d’un îlot, un contour assisté terminé ou le rappel d’une sélection prépare **Sélection uniquement** pour les outils de peinture raster. Le menu de mode reste accessible pour passer à **Libre** ou **UV uniquement**. Le mode **UV uniquement** se sert de la couverture vérifiée du template ou du maillage lorsqu’elle est disponible. Les zones revues du profil local servent de couverture en l’absence de cette ressource. **Limiter aux surfaces peinturables** intersecte le mode choisi avec les surfaces identifiées pour la peinture en écartant les protections connues.

## Stockage et échange

Le profil `.odluv` version 1 est indépendant du projet `.odl`. Il conserve le simulateur, le véhicule, le nom du template, l’empreinte du guide incorporé, les dimensions de la grille raster, les zones et leurs sélections alpha comprimées, la provenance, la revue locale et les correspondances déclarées. Le profil contient les données de sélection. Le filaire, les textures, le PSD et le maillage restent dans leurs ressources d’origine.

La bibliothèque locale est rangée sous `uv-profiles` dans le dossier d’état de la candidate. Elle retrouve automatiquement le profil lorsque le simulateur, le véhicule, la grille raster et l’empreinte du guide concordent. **Exporter…** écrit un fichier indépendant. **Importer et remplacer…** vérifie sa compatibilité avant de l’enregistrer pour le véhicule ouvert. Les archives `.odl` conservent leur schéma existant.
