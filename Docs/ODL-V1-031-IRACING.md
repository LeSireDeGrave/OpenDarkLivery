# ODL-V1-031 · iRacing

## Partir du gabarit

1. Dans l’accueil ODL, créer une livrée iRacing et choisir le véhicule. Le catalogue reconnaît le dossier `mx5 mx52016` et le PSD `Mazda MX5 2016.psd` de la Global Mazda MX-5 Cup. Pour les autres véhicules, relever le dossier exact dans l’infobulle de l’atelier de peinture iRacing, puis télécharger le PSD depuis la fiche du véhicule ou la page officielle.
2. Décompresser le gabarit dans un dossier de travail. Dans ODL, choisir **Aperçu et import du PSD**, confirmer le calque de guide UV et ouvrir l’atelier. Sur la révision qualifiée de la Mazda, ODL reconnaît par empreinte le PSD officiel et présélectionne **Wire**. **Number Blocks** reste une référence technique dans les calques.
3. Peindre et décorer dans l’atelier UV. Les sélections préparées peuvent être enregistrées dans un fichier `.odluv`; sa réutilisation vérifie l’empreinte du guide, le véhicule et la grille.
4. Pour travailler en 3D, utiliser **Associer un modèle 3D** ou **Comparer le modèle Blender avec le guide iRacing** dans ODL Connect. Vérifier l’orientation, le matériau et les surfaces sur les deux atlas, puis confirmer l’autorisation. Le Studio mixte, le Studio Photo & Vidéo et les échanges Blender utilisent ce modèle si l’association est compatible.

[Gabarits officiels](https://support.iracing.com/support/solutions/articles/31000157675-templates-to-all-iracing-cars-helmet-and-suits) · [Liste des gabarits et dossiers Trading Paints](https://www.tradingpaints.com/cartemplates)

## Livrer et installer

- Dans **Options du jeu**, indiquer le Customer ID ou le Team ID, puis choisir le numéro iRacing ou un numéro peint dans le projet. Un numéro peint s’exporte sous `car_num_<id>.tga` ou `car_num_team_<id>.tga`. Dans le simulateur, activer **Hide Car Numbers** pour l’afficher.
- iRacing accepte un TGA de carrosserie de 1024 × 1024 ou 2048 × 2048 selon le gabarit. Si le véhicule impose un canal alpha, importer en PNG gris opaque le canal officiel à la même résolution. ODL compose la carrosserie en RVB et copie ce canal dans le TGA 32 bits.
- Dans le dialogue de livraison, joindre un TGA spéculaire prêt à l’emploi ou un dossier contenant `metallic.png`, `roughness.png` et, si nécessaire, `mask-light.png`. ODL assemble les canaux rouge, vert et alpha et utilise le blanc pour le bleu. La carte est exportée avec le TGA couleur et peut être incluse à l’installation.
- Pour installer, utiliser un dossier `Documents/iRacing/paint/<véhicule>` créé par le simulateur. Fermer iRacing et suspendre la synchronisation de Trading Paints. Les TGA remplacés sont sauvegardés avec un reçu et contrôlés par empreinte. **Restaurer une version** applique le reçu de la peinture seule ou du lot peinture et spéculaire. Le MIP est géré par iRacing, qui le régénère à partir du TGA spéculaire à l’ouverture ou au rechargement de la livrée.
- Sur Trading Paints, charger manuellement le TGA couleur en choisissant le type de numéro. Pour la finition, joindre le MIP produit par le simulateur. Les fichiers d’export permettent ce transfert sans liaison de compte dans ODL.

[Spécifications iRacing](https://support.iracing.com/support/solutions/articles/31000133480-how-do-i-custom-paint-my-iracing-cars-) · [Canaux du spéculaire](https://support.iracing.com/support/solutions/articles/31000153524-paint-textures) · [Flux MIP Trading Paints](https://help.tradingpaints.com/painting/how-do-i-create-a-spec-map-file-for-use-in-iracing/)
