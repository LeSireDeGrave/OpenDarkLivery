# OpenDarkLivery

OpenDarkLivery V1.1.0 pour Windows x64, par Le Sire de Grave. Dans À propos, choisissez Découvrir CM-ACR pour ouvrir la dernière version sur GitHub.

## Manuel utilisateur de la référence V1

Le centre d’aide hors connexion et son glossaire se trouvent dans **Aide**.

### Installation et premiers pas

Sous Windows x64, le binaire actuel requiert le runtime .NET 10 ; le Studio 3D utilise WebView2. Ouvrez le raccourci officiel OpenDarkLivery. Le profil, les bibliothèques et les projets doivent rester séparés des fichiers du programme. Une mise à jour conserve une version validée de secours ; ne supprimez pas la référence avant votre validation. Le parc personnel et les ressources des jeux ne font pas partie d'un paquet public par défaut.

### Assistant de première ouverture

Sur un profil vierge, choisissez votre langue et votre thème, puis les simulateurs à préparer. La recherche lit les installations Steam des six simulateurs actifs. **Localiser** permet de choisir un autre dossier. Vous pouvez aussi passer directement à l’accueil et créer un design libre.

L’étape **Ressources** distingue les références du catalogue et les gabarits identifiés. Importez vos PSD, XCF ou guides PNG, ajoutez des modèles personnels OBJ, GLB ou glTF, ou choisissez une ressource officielle. Les téléchargements Reiza se font sur sélection et confirmation. Les imports terminés restent en bibliothèque. Validez pour enregistrer les autres réglages.

Les profils existants gardent leur parcours habituel. Pour rouvrir l’assistant, utilisez l’icône de configuration de l’accueil, le menu **Aide** ou **Affichage → Thème**. Un lancement avec un fichier conserve sa priorité.

Dans **Ressources → Compléter les ressources**, choisissez la voiture puis **Vérifier le guide**. Le compteur signale des fichiers identifiés. La vérification lit le guide et contrôle ses dimensions. Si le fichier est invalide, réimportez l’original, actualisez puis associez-le à la variante exacte dans **Créer une livrée**. Les caches PSD et XCF se reconstruisent dans le profil à partir des originaux. Conservez les fichiers importés à leur emplacement. Si vous changez de PC, copiez vos originaux et réassociez les chemins déplacés.

- **LMU et Rally** — Recherchez les gabarits dans `Support/LiveryTemplates` ou `acr/Content/LiveryTemplates` du jeu. Restaurez les fichiers du jeu si nécessaire.
- **AMS2** — Utilisez les archives proposées par Reiza. Pour les autres modèles ou si Windows ne lit pas le RAR, extrayez le PSD avec un outil compatible ou importez le guide PNG. Confirmez le profil XML et le numéro de livrée. Certains PSD nécessitent GIMP 3 pour la préparation externe.
- **AC 2014** — Vérifiez `sdk/dev/skin_templates`, le dossier de la voiture et les ressources du créateur du mod. **EVO** — Ouvrez le dossier officiel Kunos depuis la fiche, conservez chaque `EXT_Skin.psd` dans son propre dossier, puis liez la sauvegarde du garage.
- **PMR** — Importez le guide 4096 × 4096 du portail GIANTS. Pour Ford et Holden, ouvrez Straight4 puis importez le ZIP AusV8 original sans le décompresser. Pour Porsche et BMW, localisez le jeu et vérifiez ses fichiers si le matériau manque. Le convertisseur Microsoft est fourni. Exportez le ZIP, installez-le dans le dossier `mods` du profil initialisé, puis activez le mod dans le jeu.

Dans **Comment créer ma livrée ?**, suivez les étapes du jeu choisi. Vérifiez la destination et la sauvegarde avant remplacement. Un guide lisible ne confirme ni la présence du véhicule dans votre garage ni le rendu en piste.

### Choisir le jeu et le véhicule

Dans l'accueil, choisissez le simulateur, la catégorie et la variante exacte. Effacez la recherche avec sa croix ; **Réinitialiser** rétablit les filtres, tandis qu'**Actualiser** relit les ressources. Ouvrez ou associez le gabarit correspondant. Vérifiez le matériau, le canal UV et les dimensions natives : un nom ressemblant ou une image de même taille ne prouve pas une correspondance. Un véhicule sans ressource compatible reste indisponible pour le parcours natif concerné.

### Créer et organiser la décoration

Créez une forme fermée pour un aplat ou un motif ; utilisez les points et poignées pour une courbe. L'outil Texte permet de créer puis de modifier noms et numéros. Importez vos images et logos, gardez leurs proportions et contrôlez leur netteté à la taille de sortie. Les polices et droits des ressources restent à votre charge. Organisez les objets dans **Mes calques**, créez des groupes pour déplacer une composition et contrôlez l'ordre d'empilement. Les **Calques du véhicule** contiennent les éléments techniques à préserver.

### Peindre et sélectionner

Choisissez une couche de peinture modifiable, puis pinceau, aérographe, gomme ou pot de peinture. Réglez taille, dureté, tolérance et opacité selon l'outil. Une sélection limite la zone affectée. La gomme retire la peinture de sa couche ; elle ne supprime pas un objet vectoriel. Un dégradé vectoriel se règle dans le remplissage ; un dégradé peint dépend des pixels de la couche. Vérifiez sélection, verrou, masque et protection de l'alpha lorsqu'un geste semble sans effet.

### Masques couleurs et fusion

Un masque de visibilité blanc montre, noir cache, gris atténue. Un masque lié suit sa cible ; un masque indépendant garde son placement. Ne confondez pas ces masques avec les protections techniques du véhicule. L'opacité agit sur toute la cible. Le sélecteur premium permet d'ajuster une couleur et la pipette d'en prélever une ; une couleur liée suit sa référence nommée. Les seize modes de fusion, leurs différences et leurs limites sont détaillés dans le glossaire embarqué. Une fusion de calques ne crée pas un matériau natif du jeu.

### Motifs répétitions et clones

Sélectionnez une forme fermée déverrouillée puis ouvrez **Répétitions et motifs**. Choisissez le damier ou un autre motif, sa taille, son angle, ses couleurs et son fond. Rouvrez ce panneau pour le modifier. Les répétitions Ligne, Grille, Cercle et Chemin règlent le nombre et l'espacement des instances. Un clone lié suit son maître selon les propriétés liées ; une duplication indépendante ne suit plus ses modifications.

### Transformer et raccorder

Sélectionnez l'objet pour le déplacer, tourner ou cisailler. La perspective se règle dans **Effets et réglages**, par directions, valeurs ou quatre coins. Gardez un quadrilatère convexe et vérifiez les cases intérieures d'un damier, pas seulement son contour. **Appliquer** valide et laisse le panneau ouvert ; **Appliquer et fermer** valide puis ferme ; **Annuler** abandonne le brouillon depuis la dernière application. L'historique du document permet d'annuler une validation antérieure.

Les axes de symétrie opèrent dans le repère choisi. Utilisez les commandes de raccord UV pour ajuster les bords qui se rejoignent sur la carrosserie. Une symétrie de page ne garantit pas une symétrie du véhicule. Contrôlez les deux côtés dans le Studio uniquement si la correspondance modèle–atlas est établie. Le transfert surfacique dépend lui aussi de la qualité et de la couverture de cette correspondance.

### Studio 3D expérimental

Ouvrez **Modèles 3D** depuis l’accueil. La bibliothèque se construit avec vos modèles et les contributions de la communauté. Une installation neuve peut donc commencer sans voiture. Vos projets 2D fonctionnent indépendamment de la bibliothèque.

1. **Importer un modèle** accepte GLB, glTF et OBJ. Conservez les fichiers associés à côté du modèle. Pour importer plusieurs voitures, choisissez un dossier.
2. **Importer un catalogue** lit un fichier local `*.odl3d.json`. Gardez les ressources dans l’arborescence fournie. Consultez le bilan d’import puis la fiche de la voiture pour retrouver les auteurs et la licence.
3. **Contribuer au projet** indique comment proposer un modèle ou une calibration. L’ouverture d’un lien ne publie aucun fichier.
4. **Modèles natifs** distingue les fichiers repérés des révisions prises en charge. La lecture KN5 est limitée aux profils locaux reconnus et autorisés. Le bouton de chargement apparaît uniquement pour une révision admissible.

Avant de travailler sur une voiture, vérifiez la variante, le matériau peint et le canal UV. Utilisez une mire asymétrique pour contrôler les raccords sur les deux flancs. Comparez au gabarit officiel et vérifiez le résultat dans le simulateur. La présence d’un profil UV ne suffit pas à valider l’association.

### Importer un modèle et ouvrir le showroom

Importez un modèle personnel par la bibliothèque, puis sélectionnez le matériau et les UV exploitables. Le showroom aide à examiner les volumes ; un modèle non calibré ou sans correspondance démontrée ne permet pas de certifier la position en jeu. L'export générique reste distinct de l'installation native. L'édition directe de la décoration et de la peinture sur la carrosserie 3D est une évolution future, hors prérequis V1.

### Aperçu 3D — Prévisualisation de livrée

Ce modèle 3D est une représentation visuelle du véhicule destinée à la création et à la prévisualisation des livrées en temps réel.

Les formes, proportions, détails et raccords UV peuvent différer du véhicule original dans le simulateur.

Ce modèle n'est pas destiné à être utilisé comme véhicule jouable.

Dans le Studio 3D et le Showroom Premium, utilisez ⓘ pour relire cette information. La qualification UV est indiquée séparément.

Sélectionnez une surface du modèle et vérifiez le matériau et le canal UV associés au gabarit. Utilisez une mire pour repérer les inversions et les déformations. Contrôlez les raccords sur la carrosserie avec votre livrée. Enregistrez la calibration pour la variante concernée et conservez le gabarit original. Consultez le [guide de calibration UV](https://github.com/LeSireDeGrave/OpenDarkLivery-3D-Library/blob/main/UV.md).

### Finition de la carrosserie

Dans **Finitions**, ajustez l’aspect des surfaces compatibles. Examinez les reflets sous plusieurs angles dans le Showroom avant d’exporter une photographie. Vérifiez le résultat final dans votre simulateur.

### Showroom Premium

Ouvrez **Showroom** dans le Studio 3D pour voir le composite en cours. Dans le parc automobile ou la bibliothèque 3D, la même commande affiche le modèle sans créer de projet. La visualisation reste disponible sans calibration UV.

1. Choisissez Studio Premium, Alpes enneigées, Paris ou Barfleur. Faites glisser la souris pour tourner, utilisez le bouton droit pour déplacer la caméra et la molette pour zoomer. Les vues prédéfinies et **Cadrer** permettent de retrouver le véhicule.
2. En studio, utilisez **Lecture** et **Pause**, les flèches de sens et le réglage de 0,1 à 6 tours par minute. La caméra reste indépendante du plateau. Décochez **Enseigne OpenDarkLivery** pour la masquer avec son reflet.
3. Réglez le champ de vision, l’intensité, l’exposition, les reflets, les ombres et l’orientation. F11 affiche la scène seule. Échap revient aux commandes. Les préférences sont mémorisées. **Réinitialiser** rétablit les valeurs initiales.
4. Choisissez PNG, avec transparence si nécessaire, ou JPEG. Les formats proposés sont Full HD, QHD, 3840 × 2160 et 3440 × 1440. Le format sur mesure accepte de 64 à 8192 pixels par côté, dans la limite de 20 mégapixels et des capacités graphiques.
5. Sélectionnez **Dossier** ou **Projet**, puis **Capturer**, même en rotation. Sans dossier de projet, ODL utilise le dossier de projets configuré ou Images/OpenDarkLivery. La galerie affiche les 24 prises les plus récentes. Cliquez sur une vignette pour agrandir la photo.

Les captures sont indépendantes des fichiers exportés vers les simulateurs. Les décors extérieurs utilisent des panoramas illustrés créés pour ODL.

### Enregistrer et récupérer

Enregistrez en `.odl` pour conserver les objets, calques, effets et ressources éditables. Utilisez **Enregistrer sous** pour travailler sur une copie d'un ancien projet ; un ancien lecteur peut refuser un schéma plus récent. Les instantanés du projet complètent cette sauvegarde. Après une interruption, consultez le dernier fichier enregistré et les sauvegardes disponibles. Un export texture seul ne reconstitue pas le projet. L'historique Annuler/Rétablir de la session n'est pas une sauvegarde indépendante.

### Exporter puis installer la livrée

Consultez **Texture finale**, effectuez le préflight et choisissez le profil réel du véhicule. Les guides UV ne sont pas la peinture à livrer. LMU produit `customskin.tga` et `customskin_region.tga`. AMS2 respecte les dimensions du BODY, son format natif et la couverture confirmée ; le parcours BC3/DXT5 conserve l'alpha et les zones protégées. Ne forcez pas une conversion BC3 vers BC1. Les en-têtes DDS DX10 restent refusés par le lecteur DXT5 actuel.

Dans **Installer**, vérifiez destination, véhicule, identifiants, slot et sauvegardes avant de confirmer. L'assistant utilise les conventions du profil ; **Restaurer une version** propose les sauvegardes compatibles. Ne remplacez pas manuellement des fichiers du jeu pour contourner un refus. Le succès de la transaction ou du showroom ne remplace pas l'observation de la bonne livrée sur la bonne voiture dans le jeu.

### Compatibilités et ressources manquantes

Les six parcours actifs sont LMU, AMS2, AC 2014, EVO, Rally et PMR. Les preuves et restrictions exactes figurent dans le bilan V1. Les gabarits AMS2 manquants se complètent progressivement ; les slots doivent être confirmés dans le build du jeu. EVO dispose localement de 73 PSD officiels et de 67 associations démontrées : 240Z Tuned, AE86 Tuned, Supra V2 Drift, Ferrari F2004, Ferrari SF-25 et Mercedes-AMG GT2 restent non associés. Les modèles et gabarits personnels ne sont pas distribués avec le logiciel.

### Dépannage courant

- Recherche vide : effacez la saisie puis réinitialisez les filtres. Actualiser conserve leur rôle de filtrage.
- Objet sans effet visible : contrôlez calque actif, visibilité, opacité, verrouillage, masque et sélection ; ne supprimez pas une protection technique.
- Export refusé : lisez le préflight, contrôlez identité du véhicule, guide, dimensions, matériau et couverture. Associez une ressource vérifiée au lieu de renommer arbitrairement un fichier.
- Studio indisponible : vérifiez WebView2, le modèle et ses ressources externes ; utilisez le document 2D et l'export générique lorsque le parcours le permet.
- Police ou image différente après réouverture : vérifiez les ressources du document et la police du poste, puis rouvrez une copie enregistrée.
- Livrée absente en jeu : vérifiez le véhicule exact, la destination, le slot ou le mod activé et les instructions de l'assistant. Conservez les sauvegardes jusqu'à confirmation.
