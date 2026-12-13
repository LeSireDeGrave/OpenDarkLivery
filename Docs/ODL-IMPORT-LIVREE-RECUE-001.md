# Installer une livrée créée ou reçue

**ODL-IMPORT-LIVREE-RECUE-001 · 12 décembre 2026**

Depuis un projet ODL, sélectionner **Installer ma livrée**. Pour une livrée reçue, choisir **J’ai une livrée** sur l’accueil ou y déposer un fichier compatible. Aucun projet n’est nécessaire pour ce second parcours.

Les deux entrées ouvrent l’assistant **Choisir → Installer → Visualiser**. Le mode manuel reste accessible. Avant de confirmer, vérifier le véhicule et les fichiers qui seront remplacés. Le transfert s’effectue localement. Le [registre fonctionnel](REGISTRE-FONCTIONNEL.md) précise les véhicules et les étapes vérifiés en jeu.

## Project Motor Racing

Choisir un ZIP natif de type Livery. L’assistant lit les références des voitures et la miniature, puis propose l’installation dans le dossier `mods` du profil PMR. Le mode manuel permet aussi d’exporter le ZIP. [Création Porsche, mise à jour et restauration](ODL-PMR-ASSISTANT-INSTALLATION-001B.md)

## Assetto Corsa (2014)

**ODL-AC-ASSISTANT-INSTALLATION-001**

1. **Choisir.** Dans l’atelier, choisir le modèle exact parmi les voitures installées. Sélectionner le filaire de carrosserie du SDK ou du mod. Au récapitulatif, partir d’une base unie ou sélectionner une peinture existante avec son aperçu. Pour une réception, ouvrir un ZIP, un fichier `ui_skin.json`, un DDS reconnu ou déposer le dossier de la livrée. Une arborescence `content/cars/<modèle>/skins/<livrée>` identifie le modèle. Pour une texture isolée dont le nom est commun à plusieurs jeux, préférer le dossier. Vérifier la voiture et le DDS proposé.
2. **Installer.** Créer une livrée distincte par défaut. Les DDS compatibles du paquet sont conservés sans réencodage. Pour une mise à jour, choisir explicitement la livrée existante. ODL sauvegarde et remplace seulement la carrosserie. Les accessoires, les matériaux et les miniatures existants restent en place. Fermer la session de conduite ou le showroom avant le transfert. La restauration vérifie les empreintes des fichiers.
3. **Visualiser.** Actualiser la liste du modèle dans le jeu ou Content Manager. Sélectionner la livrée au showroom puis en piste en vue extérieure. En l’absence de `preview.jpg` sur une nouvelle livrée, ODL demande une photo au showroom installé par Steam. Pour reprendre une photo après retouche, choisir **Actualiser la vignette avec le showroom**, jeu et Content Manager fermés. ODL sauvegarde les images remplacées et rétablit les réglages du showroom. Si la photo échoue, la livrée reste installée. Une photo du showroom confirme le rendu statique uniquement.

Le mode manuel permet de sélectionner la racine du jeu et la texture de référence. L’atelier accepte un guide fourni par l’utilisateur si aucun gabarit exploitable n’est détecté. Aucun modèle KN5, fichier de physique, réglage Content Manager ou script du jeu n’est modifié. Les paquets protégés et les scripts additionnels restent hors du transfert.

## Automobilista 2

**ODL-AMS2-INSTALLATION-REGRESSION-001 et ODL-AMS2-ASSISTANT-PREMIUM-001**

Depuis un projet, vérifier la variante de la voiture avant de choisir la destination. Pour un ancien projet Oreca 07 utilisant le gabarit commun, distinguer la LMP2 IMSA de la LMP2 Gen 1. Le choix reste associé au projet et à son atlas. Les deux variantes utilisent des fichiers de personnalisation distincts.

Le catalogue réunit les références disponibles, les relevés du sélecteur et les personnalisations locales. Le numéro de course, l’identifiant du serveur et le slot du jeu ont des usages différents. Si la correspondance est incertaine, vérifier l’identifiant affiché dans AMS2 pour la variante et le build actifs. Les vignettes du sélecteur restent locales.

1. **Choisir**. Ouvrir ou déposer un DDS de carrosserie, un XML AMS2 accompagné de ses textures ou un ZIP compatible. Si le paquet contient plusieurs livrées, en choisir une. ODL demande le véhicule et la variante lorsque les indices disponibles ne suffisent pas. Un dossier commun Oreca ne départage pas LMP2 IMSA et Gen 1. Les indices contradictoires bloquent l’import. Les cartes présentent le catalogue et les personnalisations locales avec les miniatures disponibles. Toute candidate est sélectionnable. Les correspondances incertaines passent par le contrôle existant avant installation. Un numéro de course ou un identifiant du paquet ne décide jamais de la destination.
2. **Installer**. Contrôler la voiture, la catégorie et le slot. Fermer le jeu et confirmer le remplacement. L’assistant vérifie les sources et la destination, sauvegarde les fichiers concernés et installe le DDS natif sans conversion. Avec un BODY seul, le nom, les plaques et la miniature de la destination peuvent rester ceux de la livrée remplacée.
3. **Visualiser**. Ouvrir AMS2 et sélectionner la destination indiquée. Comparer la carrosserie dans le showroom. Le message « Fichiers installés » atteste le transfert uniquement. Jeu fermé, « Restaurer la livrée précédente » utilise la sauvegarde contrôlée. « Modifier dans ODL » ouvre une copie indépendante de la texture sous forme d’image aplatie, sans reconstituer les calques d’origine.

Le parcours est guidé par défaut. Le mode manuel reste accessible. Annuler avant confirmation laisse l’installation du jeu intacte.

## Formats et protections AMS2

- Le DDS BODY doit respecter les dimensions et le format du profil AMS2. Le lecteur accepte DXT1 avec les niveaux de détail requis et BC3/DXT5 pour le profil McLaren 720S GT3 Evo. La miniature facultative est contrôlée séparément.
- Un seul XML de véhicule reconnu ou `override.xml` est admis. Chaque entrée de `USER_OVERRIDES` comporte un BODY et éventuellement une PREVIEWIMAGE. Les références restent dans le paquet ou sous le dossier du XML local. Pour un pack avec plaques, accessoires ou fichiers annexes, ouvrir directement le DDS BODY. Le XML fourni ne remplace jamais le XML du jeu.
- Le ZIP est inventorié puis lu en mémoire, sans extraction sur disque. Limites de 128 entrées, 512 Kio par XML, 64 Mio par DDS et 192 Mio au total. Seuls les formats ZIP stocké ou Deflate et les fichiers DDS/XML contrôlés sont admis. Les chemins dangereux, doublons normalisés, liens, archives imbriquées ou chiffrées, CRC invalides et contenus incompatibles entraînent un refus. Les DTD et références XML externes sont désactivées. Aucun programme reçu n’est lancé.
- Les empreintes des sources sont revérifiées avant installation. Les reçus des imports sont séparés de ceux des créations et associés au véhicule et à la texture. La destination, le XML actif, le DDS et la sauvegarde sont contrôlés pour la reprise et la restauration.

## Assetto Corsa Rally · ODL-RALLY-ASSISTANT-INSTALLATION-001

1. **Choisir**. Partir d’un projet ODL et choisir sa variante, ou utiliser « J’ai une livrée » pour un ZIP, un fichier `livery.json` ou une carrosserie `body_livery_albedo.dds` ou `.png`. Le dépôt du dossier de la livrée à l’accueil fonctionne aussi. Pour un paquet multiple, sélectionner une entrée. ODL reconnaît les noms des 20 profils et les noms de dossiers du jeu. Lorsque la voiture reste indéterminée, la choisir dans la liste. En cas de conflit, vérifier le paquet.
2. **Installer**. Contrôler le véhicule et l’icône, puis confirmer une fois le jeu fermé. ODL trouve le dossier dans Documents/My Games/acr/Liveries et utilise un sous-dossier distinct par projet et variante ou par voiture et carrosserie reçue. Le bouton d’information donne le chemin exact et le détail des fichiers. Les DDS natifs compatibles sont conservés. Les PNG de textures sont convertis selon la carte. ODL prépare les réglages et l’icône s’ils manquent et ajoute le vitrage transparent pour la 306 sans bandeau. Une mise à jour sauvegarde les fichiers remplacés ou retirés.
3. **Visualiser**. Ouvrir Rally depuis le guide et retrouver la voiture dans My Liveries. Contrôler le rendu au garage et en spéciale. Pour revenir en arrière après une mise à jour, quitter le jeu et restaurer une sauvegarde compatible. Une première installation ajoute une livrée indépendante.

Le mode manuel reste accessible. Les imports restent locaux. Le lecteur commun contrôle les archives en mémoire et vérifie de nouveau les sources avant écriture. La sélection des ressources Rally suit le guide local `acr/Content/LiveryTemplates/README.pdf` et les exemples du jeu. Les cartes de bandeau sont limitées aux 13 profils qui fournissent le gabarit correspondant.

## Assetto Corsa EVO · ODL-ACEVO-ASSISTANT-INSTALLATION-001

1. **Choisir**. Partir d’un projet EVO dans ODL ou ouvrir « J’ai une livrée » à l’accueil. Accepter un ZIP, `external_livery.json`, `EXT_Skin_C.png` ou le dépôt d’un dossier de livrée. Choisir la livrée du paquet, puis la carte de la voiture sauvegardée. La date et les premiers caractères de son identifiant distinguent deux voitures du même modèle. L’assistant affiche la miniature quand elle est disponible. Si aucune sauvegarde ne convient, créer une voiture avec une finition standard dans « Mes voitures », fermer EVO et actualiser le garage.
2. **Installer**. Contrôler le véhicule, la variante du projet et le type d’opération. ODL prépare les textures et le manifeste dans le profil détecté et conserve les PNG natifs compatibles. Le moteur ajoute un masque noir `EXT_Skin_D.png` aux carrosseries sans masque ni réglage de zone. Il conserve les masques et les réglages de matière fournis. ODL rattache les matériaux au SavedCar local. Les sauvegardes de voitures incluses dans un paquet servent uniquement à identifier le modèle. ODL ne les copie pas dans le garage. L’installation exige une confirmation et la fermeture du jeu. La mise à jour conserve une sauvegarde de la version précédente, fichiers générés compris. Les voitures associées à d’autres livrées restent protégées.
3. **Visualiser**. Lancer EVO et retrouver la voiture choisie dans « Mes voitures ». Vérifier le rendu dans la personnalisation puis en piste. Pour revenir à une version antérieure, fermer le jeu et choisir « Restaurer la livrée précédente ». Le mode manuel reste accessible.

## Le Mans Ultimate · ODL-LMU-ASSISTANT-INSTALLATION-001

1. **Choisir**. Partir d’un projet LMU avec son gabarit et ses protections ou ouvrir « J’ai une livrée ». Sélectionner un ZIP, `customskin.tga`, `customskin_region.tga` ou déposer le dossier. ODL recherche la paire côte à côte. Une miniature PNG peut accompagner la livrée. Choisir le modèle et la catégorie si le paquet ne les identifie pas. Les 35 profils utilisent 34 PSD distincts, dont un atlas WEC partagé par deux Oreca.
2. **Installer**. Fermer LMU et confirmer la destination. Le showroom partage une seule paire dans `UserData/Liveries`. ODL vérifie la carrosserie et la carte des matériaux de 4 096 × 4 096 px. Les TGA natifs non compressés sont conservés à l’identique. Les TGA RLE sont décompressés. Si les régions manquent, ODL consulte le PSD officiel du modèle choisi et demande la carte si les couches ne permettent pas de la reconstruire de façon fiable. Le mode manuel reste accessible. « Restaurer la livrée précédente » liste les sauvegardes compatibles avec la paire en place.
3. **Visualiser**. Dans LMU, ouvrir **Teams → Liveries → Apply to a New Car**, sélectionner le même modèle et cliquer sur **Reload**. Contrôler peinture et matériaux. **Upload** constitue une démarche distincte soumise à approbation. L’accès en course dépend des conditions de LMU. ODL ne publie et n’assigne aucune livrée. [Guide officiel Studio 397](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate)

## Transfert et restauration

Pour AMS2, `Ams2ReceivedLivery` fournit les ressources contrôlées à l’assistant Premium. La sélection passe par `Ams2SlotCatalog` et `Ams2GameLiveries`. `Ams2Overrides` prépare les modifications à partir du XML local. `LiveryGuideTransfer` et `LiveryDelivery` assurent le transfert et la restauration communs aux créations et aux imports.

| Profil existant | Périmètre |
| --- | --- |
| Automobilista 2 | Catalogue et identifiants vérifiés séparément. Les variantes LMP2 IMSA et Gen 1 sont distinctes. |
| Le Mans Ultimate | Le profil de jeu, la préparation des régions et le moteur de transfert existants alimentent l’assistant du showroom. |
| Assetto Corsa EVO | Les deux parcours partagent les cartes du garage, le transfert contrôlé et la restauration des dossiers ExternalLiveries. |
| Assetto Corsa Rally | Création et réception via les trois étapes Premium, avec accès manuel. |
| Assetto Corsa (2014) | Voiture et carrosserie détectées localement. Nouvelle livrée distincte ou remplacement confirmé du DDS avec sauvegarde. |
| Project Motor Racing | Création et réception d’un ZIP de livrée, installation locale, mise à jour et restauration. |

Les parcours des six simulateurs fonctionnent sans Studio 3D ni AutoMesh.
