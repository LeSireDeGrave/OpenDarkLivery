# ODL Connect pour Blender 5

ODL Connect relie un projet Blender à un projet autonome OpenDarkLivery. Le dossier d’échange contient les fichiers nécessaires aux deux applications. On peut fermer Blender pendant la création de la livrée, puis fermer ODL avant de récupérer les textures.

## Installation

1. Dans Blender 5.0, ouvrir **Édition → Préférences → Obtenir des extensions**. Dans le menu en haut à droite, choisir **Installer depuis le disque**, puis sélectionner `ODL-Connect-1.0.0.zip`.
2. Dans la vue 3D, ouvrir la barre latérale avec **N** et choisir l’onglet **ODL**.
3. Renseigner un dossier d’échange local. Pour les commandes qui lancent ODL, renseigner l’exécutable ou la variable d’environnement `ODL_EXECUTABLE`. L’exécutable disponible sur le PATH est également détecté.
4. Dans ODL, ouvrir **Importer depuis Blender · ODL Connect** depuis l’accueil ou **Fichier → ODL Connect · Blender**. Depuis ce menu, ODL peut aussi ouvrir un `.blend` avec Blender et choisir manuellement son exécutable. ODL détecte Blender dans le PATH et les emplacements habituels de Windows et macOS. La variable `ODL_BLENDER` permet d’indiquer un autre emplacement.

## Créer et actualiser la livrée

1. En mode Objet, utiliser **Envoyer le modèle vers ODL** pour les maillages visibles ou **Envoyer les objets sélectionnés** pour restreindre le périmètre. **Envoyer les cartes UV** ajoute un inventaire qui référence les cartes de coordonnées transmises dans le GLB. Le champ **UV préférés** accepte le nom Blender exact.
2. Dans ODL, ouvrir le dossier d’échange et cocher les matériaux à peindre. Choisir la carte UV de chaque atlas. ODL prépare les guides et la couverture de triangles, incorpore le GLB et ouvre l’atelier mixte. La largeur et la hauteur initiales viennent de Blender. On peut ensuite ajouter des atlas dans l’atelier.
3. Enregistrer le projet `.odl`. Pour associer un projet déjà créé à partir du même GLB, utiliser **Associer le projet ODL ouvert**. Les identifiants de liaison et l’empreinte du GLB sont enregistrés dans le projet. À la session suivante, sélectionner à nouveau le dossier local dans ODL.
4. Utiliser **Actualiser les textures Blender** pour publier les PNG de décoration à leur résolution de travail. **Envoyer vers Blender · textures et GLB décoré** ajoute un modèle autonome avec les cartes PBR compatibles. On peut aussi publier automatiquement à chaque enregistrement ODL pendant la session.
5. Dans Blender, cliquer sur **Actualiser les textures** ou cocher **Actualiser automatiquement**. Les PNG sont intégrés au fichier Blender lors de son enregistrement. Pour un matériau Principled direct, l’extension raccorde une superposition alpha à l’entrée Couleur de base. Si le graphe est complexe, elle prépare les nœuds Image et Carte UV et indique le raccordement à réaliser. Pour charger de nouveaux objets, choisir **Importer un nouveau modèle décoré**.

Pour ouvrir la démonstration sur un autre poste, garder les deux projets et le dossier `exchange` ensemble. Renseigner le nouvel emplacement du dossier dans chaque application. Les deux projets conservent leurs ressources incorporées et restent consultables séparément.

## Correspondances et formats

- La liaison conserve un UUID par objet et matériau Blender. Des empreintes vérifient le maillage, les emplacements de matériaux et toutes les cartes UV. Une sélection dont le matériau est partagé avec des objets hors périmètre doit être élargie ou disposer d’un matériau distinct avant actualisation.
- Une modification incompatible des UV ou du maillage exige une nouvelle référence et une nouvelle liaison dans un dossier vide. Un résultat produit pour un autre projet dans le même dossier est refusé.
- Le GLB de retour préserve les cartes compatibles du modèle d’échange, dont les normales, la rugosité, la métallicité, l’occlusion et l’émission lorsqu’elles sont présentes. Le retour dans le projet Blender existant intervient uniquement sur la décoration et laisse les autres entrées du shader en place. Lorsque la texture couleur d’origine et la décoration emploient des cartes UV différentes, utiliser l’actualisation dans le projet Blender afin de conserver ces deux cartes.
- Les données Blender spécifiques, dont les animations et les modificateurs, restent dans le fichier `.blend`. L’échange GLB transporte les données représentables par le format et l’exporteur de Blender.

## Protocole local v1

`source.json` annonce la liaison, le GLB, ses identifiants et les UV exploitables. `result.json` annonce le projet, sa révision, les PNG de chaque atlas et, si demandé, le GLB décoré. Les ressources portent leur empreinte SHA-256 dans leur nom. Chaque manifeste est remplacé atomiquement après écriture de ses ressources. Les mises à jour changent uniquement les images dont le contenu ou la carte UV a changé.

Les sources Python et le manifeste sont dans `Extensions/ODLConnect`, sous GPL-3.0-only. Le ZIP se construit avec `blender --command extension build --source-dir Extensions/ODLConnect`. L’extension utilise les API de Blender et sa bibliothèque Python standard. [Extension Blender](https://docs.blender.org/manual/en/5.0/advanced/extensions/getting_started.html) · [API glTF Blender 5.0](https://docs.blender.org/api/5.0/bpy.ops.export_scene.html)

Le modèle de démonstration Car Concept provient du catalogue Khronos. Les fichiers de démonstration et leurs textures restent en dehors du ZIP et du dépôt. [Licence et crédits du modèle source](https://github.com/KhronosGroup/glTF-Sample-Assets/blob/main/Models/CarConcept/LICENSE.md)
