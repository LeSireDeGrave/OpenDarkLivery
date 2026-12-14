# ODL-V1-2D-JEUX-001 — Recette des livrées 2D

Le 13 décembre 2026, Project Motor Racing rejoint le périmètre V1. La [fiche PMR](ODL-PMR-ASSISTANT-INSTALLATION-001.md) consigne les vérifications de ses deux parcours.

**V1 — Création et installation des livrées 2D : PRIORITÉ ABSOLUE.**

**Reconstruction 3D autonome : TEMPORAIREMENT SUSPENDUE.**

## ODL-PERIMETRE-V1-002 · 12 décembre 2026

L’offre actuelle regroupe LMU, Rally, EVO, AMS2 et Assetto Corsa (2014). Pour AC 2014, utiliser les [deux parcours Premium](ODL-IMPORT-LIVREE-RECUE-001.md#assetto-corsa-2014). Voir le [registre des qualifications](REGISTRE-FONCTIONNEL.md) pour la Mazda MX5 Cup. RaceRoom et RENNSPORT sont suspendus faute de procédure d’import personnel établie.

Les recettes ci-dessous constituent l’historique. Les actions iRacing sont suspendues jusqu’à acquisition du simulateur et les actions LibreCorsa sont retirées du programme.

## ODL-UX-SIMPLIFICATION-JEUX-001 — Parcours 2D historiques

| Simulateur | Ce qu’ODL prend en charge | Action à faire dans le jeu ou son client |
| --- | --- | --- |
| Automobilista 2 | Détection Steam et du build. Pour l’Oreca 07 LMP2, récupération du PSD Reiza, contrôle de son empreinte et association du filaire. L’installateur encode le BODY DDS selon le profil, prépare l’entrée XML et sauvegarde les fichiers avant remplacement. | Si aucun slot n’est attesté, afficher les IDs avec `-showLiveryIDs`, relever celui de la livrée à remplacer, quitter AMS2 puis le confirmer dans ODL. Contrôler ensuite les faces de la voiture en jeu. [Guide Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/) |
| Le Mans Ultimate | Détection Steam, recherche des gabarits dans `Support/LiveryTemplates` et export de la paire de TGA pour le showroom. Installation et restauration vers `UserData/Liveries`. | Ouvrir la bonne voiture dans le showroom et recharger les textures. La publication, son approbation et l’assignation se font dans LMU. [Guide Studio 397](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate) |
| Assetto Corsa Rally | Détection Steam, recherche du gabarit carrosserie pour le modèle, création du DDS, du manifeste et de l’icône, installation par véhicule. L’installateur peut remettre une version sauvegardée du même projet. | Choisir le modèle et la livrée en jeu, puis vérifier le rendu au garage et en spéciale. Les instructions propres au build se trouvent dans `acr/Content/LiveryTemplates/Readme.pdf`. [Documentation 505 Games](https://support.505games.com/hc/en/assetto-corsa-rally/articles/assetto-corsa-rally-0-6-update-steam-6) |
| Assetto Corsa EVO | Détection Steam, lien vers le dossier officiel connu, sélection d’une sauvegarde compatible, PNG et manifeste `external_livery.json`, installation et restauration du paquet lié. | Créer une finition compatible dans **Mes voitures** puis sélectionner la livrée externe sur cette même voiture. [Guide Kunos](https://docs.google.com/document/d/1djiHP4WTgt3l3LT41PaN7xJxW6SI4MMlRRsJNi2y-Ww/edit) |
| iRacing | Détection du dossier de peintures lorsqu’il existe, lien vers les gabarits officiels, calcul du nom TGA à partir de l’identifiant saisi, installation et restauration sous le dossier validé. | Récupérer le PSD du véhicule et le véritable identifiant pilote ou équipe. Ouvrir une session d’essai depuis iRacing. [Guide iRacing](https://support.iracing.com/support/solutions/articles/31000133480-how-do-i-custom-paint-my-iracing-cars-) |
| LibreCorsa | Détection du dossier de mods initialisé par Desktop, génération du ZIP et de ses crédits, installation et sauvegarde des versions. | Ouvrir LibreCorsa Desktop, importer le ZIP via **Mods** si nécessaire et sélectionner la livrée dans le garage. [Guide LibreCorsa](https://docs.librecorsa.org/modding/liveries/) |

Le guide **Voir dans le jeu** permet de lancer depuis Steam AMS2, LMU, Rally et EVO quand leur installation est détectée. Pour AMS2, l’aide **?** de l’installateur offre un lancement avec les identifiants pour la session en cours et la copie de l’option pour un lancement manuel. ODL ne modifie aucun réglage Steam pour ce lancement. [Options de lancement Steam](https://help.steampowered.com/en/faqs/view/7D01-D2DD-D75E-2955)

### Oreca 07 LMP2 · qualification

- Dans le catalogue AMS2, **Utiliser le gabarit officiel Reiza** réutilise un PSD vérifié ou récupère l’archive officielle. L’option **Importer une archive Reiza locale…** est disponible sous les ressources avancées. L’empreinte du PSD détermine si ODL peut associer le filaire à la voiture.
- Sur le build Steam `25391793`, le XML de distribution de l’Oreca contient des exemples commentés. Aucun identifiant utilisable n’a été attesté dans les ressources locales examinées. ODL attend une observation en jeu et la rattache au véhicule et au build. [Relevé des IDs expliqué sur le forum Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/page-87)
- La recette 2D rejoue l’import depuis l’archive officielle téléchargée, le refus d’un PSD altéré, l’association du filaire, la peinture noire, les bandes rouges et argent, le placement de trois logos PX, la sauvegarde et la réouverture. Le préflight passe et la texture finale correspond au DDS BC1 décodé. [Filaire et livrée](../artifacts/odl-ux-simplification-jeux-001/final/01-atelier-filaire-et-livree.png) · [Mesures](../artifacts/odl-ux-simplification-jeux-001/final/04-preflight-odl.json)
- L’installateur vérifie en isolation l’option copiée, l’état prêt, l’annulation sans écriture, la confirmation, la sauvegarde et la conservation des autres entrées. **Restaurer une version** propose les sauvegardes compatibles avec les fichiers en place pour AMS2, LMU et iRacing. Sur la copie AMS2, la restauration retrouve le XML d’origine. Le changement de build invalide l’identifiant de test. L’identifiant de cette recette isolée est artificiel. Le lancement Steam, l’installation active et le rendu AMS2 restent à qualifier sur le Bureau 2. [Aide en ODL](../artifacts/odl-ux-simplification-jeux-001/final/01-installer-ams2-aide.png)
- Les recettes des autres véhicules et builds restent individualisées ci-dessous. Le lancement depuis ODL et l’ensemble du parcours revu n’ont pas été rejoués dans leurs simulateurs.

### Livraison AMS2 et palette · 11 décembre 2026

La Release canonique `E:/OpenDarkLivery/Development/bin/OpenDarkLivery.Candidate/Release/net10.0` contient le dialogue AMS2 avec l’aide de lancement `-showLiveryIDs` et la suppression du bandeau de couleurs. L’empreinte SHA-256 de l’assembly livré est `C277B87001C635884B493D42A9A3294472EFEB04201FD415C2363705FC59DC71`. La Release précédente est conservée dans `E:/OpenDarkLivery/Recovery/avant-ux-palette-ams2-4c4048f66aa0`.

La recette automatisée a chargé le projet PX modifié de la bibliothèque de l’utilisateur. Son empreinte est identique avant et après le contrôle. Le canevas rejoint la barre d’état dans les trois thèmes, avec la bordure existante de deux unités. Les sélecteurs contextuels, la pipette et les favoris de peinture demeurent accessibles. [Clair](../artifacts/odl-ux-palette-001/Clair.png) · [Sombre](../artifacts/odl-ux-palette-001/Sombre.png) · [Sport Racing](../artifacts/odl-ux-palette-001/Sport.png)

Le raccourci Bureau a été identifié et la Release qu’il sélectionne a été contrôlée sur disque. Le contrôle utilisateur sur le Bureau 2, le lancement AMS2, le relevé d’un slot réel et l’installation active restent ouverts.

### ODL-UX-ASSISTANT-INSTALLATION-001

L’action **Installer** ouvre par défaut le guide AMS2. **Je le fais manuellement** rend le dialogue existant accessible à chaque étape. Le guide vérifie le projet, détecte Steam et aide à afficher puis relever l’identifiant dans AMS2. Il peut demander au jeu de se fermer, attend sa fermeture et demande confirmation avant la sauvegarde et l’écriture. Il propose ensuite de relancer le jeu. Une miniature issue d’une capture du showroom peut être ajoutée après l’installation. Le dossier, la variante, le numéro saisi et la position du guide sont enregistrés localement pour ce projet, ce véhicule et ce gabarit. Un slot confirmé reste lié au build qui a servi à son relevé.

Les illustrations se chargent à la demande depuis leur source. Deux captures d’AMS2 montrent le repère **ID** sur des voitures différentes, dont une annotée d’une flèche. La capture de THK84 montre le champ d’options dans Steam. [Sélecteur AMS2](https://forum.reizastudios.com/threads/new-custom-livery-system-ams2-v1-0-6-2.14468/) · [Exemple annoté](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/page-28) · [Options de lancement Steam](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/page-96)

Le numéro saisi suit le passage entre les deux modes. Après une installation en mode manuel, le guide reprend à **Voir la voiture dans AMS2** si les fichiers installés correspondent au reçu. La recette isolée vérifie le passage par le préflight, la reprise dans les deux modes, l’annulation sans écriture, la sauvegarde avant remplacement et l’ajout de la miniature sans modifier le DDS carrosserie. Le numéro de test est artificiel. Le lancement, la fermeture commandée et le rendu avec un slot réel restent à contrôler sur le Bureau 2.

Les prochains guides reprennent la confirmation, la sauvegarde et la reprise aux étapes propres à leur simulateur.

| Simulateur | Étape à guider |
| --- | --- |
| Le Mans Ultimate | Confirmer le modèle et la paire de TGA, puis guider le rechargement dans le showroom. La publication s’effectue dans LMU. |
| Assetto Corsa Rally | Pointer le dossier du modèle, sauvegarder la version remplacée et guider la sélection au garage puis en spéciale. |
| Assetto Corsa EVO | Choisir le véhicule sauvegardé compatible avant d’installer son paquet et guider la sélection de la livrée externe dans Mes voitures. |
| iRacing | Saisir l’identifiant pilote ou équipe, vérifier le dossier de peinture, puis ouvrir une session d’essai sur la bonne voiture. |
| LibreCorsa | Détecter le dossier des mods ou guider l’import du ZIP depuis Desktop, puis ouvrir la voiture au garage. |

### Préparation après la recette utilisateur AMS2

Le propriétaire a confirmé le rendu de PX dans le showroom d’AMS2 sur l’Oreca 07 LMP2, slot 55, build `25391793`. Il indique avoir utilisé l’assistant sans difficulté et a choisi de terminer sans miniature.

Les cinq guides reprendront l’ouverture guidée et le passage au mode manuel, la reprise par livrée, la confirmation avec une cible lisible et le contrôle de restauration. Le déploiement se fera par simulateur après une recette utilisateur complète. Rally puis LMU sont les premiers candidats, car une voiture a déjà été observée dans chacun de ces jeux.

| Priorité | Cible de recette | Contrôle d’installation à préparer |
| --- | --- | --- |
| 1 · Rally | Peugeot 306 II Maxi Kit Car | Identifier la variante et le dossier de sa livrée, vérifier les fichiers de carrosserie et le manifeste, préserver une autre livrée du même véhicule, puis contrôler le garage et une spéciale. |
| 2 · LMU | Porsche 911 RSR-19 GTE | Montrer que les deux TGA remplacent les fichiers partagés du showroom, confirmer le modèle au chargement, puis vérifier le rendu après rechargement dans LMU. |
| 3 · AC EVO | Porsche 911 GT3 Cup (992) | Associer une sauvegarde créée dans **Mes voitures**, présenter le véhicule et la finition sélectionnés, puis vérifier l’affichage du paquet externe sur cette même sauvegarde. |
| 4 · iRacing | Global Mazda MX-5 Cup | Demander l’identifiant pilote ou équipe observé et vérifier le nom du TGA dans le dossier du modèle. Qualifier l’affichage dans une session de ce compte. |
| 5 · LibreCorsa | Porsche 963 LC-LMDH | Confirmer la destination de mods et l’identité du paquet. Proposer l’import du ZIP depuis Desktop si nécessaire, puis contrôler la sélection dans le garage. |

## État par véhicule

| Simulateur et véhicule de recette | Format et ressources | Export et transfert | Affichage en jeu |
| --- | --- | --- | --- |
| Le Mans Ultimate · Porsche 911 RSR-19 GTE | PSD de Steam, TGA couleur 32 bits et TGA régions 24 bits à 4 096 × 4 096, protection du gabarit. La sortie du guide est non compressée. L'option showroom reprend l'origine bas-gauche et le RLE de la peinture observés. | Réencodage de la paire historique et transfert avec restauration isolée. Le TGA couleur actuellement en place diffère du témoin historique. | Affichage historique en showroom. Nouvelle observation à consigner avec le build et la livrée testée. |
| Assetto Corsa Rally · Peugeot 306 II Maxi Kit Car | PNG Body et Windows de Steam. Carrosserie DDS BC3 avec alpha à 4 096 × 4 096, `livery.json`, icône 48 × 48 et cartes annexes selon la livrée. | Installations antérieures dans le dossier exact `Peugeot306IIMaxiKitCar`. La recette isolée vérifie la création et le remplacement restaurable d'une livrée du même projet. | Affichage confirmé par le propriétaire dans le sélecteur, au parc d'assistance et au départ d'une spéciale, lors du lot 010. [Compte rendu](ODL-3D-FORM-011.md) |
| Assetto Corsa EVO · Porsche 911 GT3 Cup (992) | PSD Kunos, atlas couleur PNG à 4 096 × 4 096, cartes compatibles, manifeste `external_livery.json` lié au SavedCar exact. | Export et installation/restauration en dossier isolé. Le paquet natif dépend d'un SavedCar compatible. Le PNG de travail reste accessible si l'association manque. | Installation active et rendu de la voiture sauvegardée à confirmer. |
| Automobilista 2 · Mercedes-AMG GT3 Evo | Gabarit BODY Reiza. DDS BC1 à 4 096 × 6 144 avec mipmaps, entrée BODY et miniature facultative. D'autres véhicules et slots peuvent exiger un autre encodage, notamment le McLaren en BC3. | Le slot 54 et ses fichiers BODY, XML et miniature ont été traités dans les recettes antérieures. Le transfert/restauration du McLaren 720S GT3 Evo a aussi été rejoué en isolation à partir du XML et du DDS du jeu installé. | Affichage historique du slot 54. Rejouer si le build, le gabarit ou le slot changent. |
| iRacing · Global Mazda MX-5 Cup | PSD officiel Mazda, TGA pilote/équipe au format du gabarit, variantes de numéro et carte spéculaire facultative. | Import du PSD officiel, sélection UV, raster, numéro vectoriel, réouverture, export 24/32 bits et restauration rejoués en isolation. Le dossier iRacing de la Mazda et l'identifiant pilote ou équipe sont nécessaires pour la recette active. | Session locale à confirmer. [Précisions iRacing](ODL-V1-031-IRACING.md) |
| LibreCorsa · Porsche 963 LC-LMDH | PNG Guide officiel à 2 048 × 2 048, gabarit verrouillé. ZIP contenant `mod.json`, `skins/livree/atlas.png` et les crédits. Le modèle 3D est facultatif. | Création 2D, réouverture V6, export et transfert isolé. Réinstallation vers le même paquet et sauvegarde des versions dans `LibreCorsa/ODL-LiveryBackups`, en dehors du dossier de mods. | Sélection de la Porsche et affichage dans LibreCorsa Desktop à confirmer. [Guide officiel](https://docs.librecorsa.org/modding/liveries/) |

Les autres gabarits LibreCorsa reconnus couvrent les LC25 et LC26 (par vues ou dépliés), la Mercedes-AMG GT3 Evo et la BMW M4 GT3 Evo. La recette Porsche vérifie que la rotation d’affichage laisse la texture identique et que le guide visible reste exclu des pixels livrés. Les gabarits des deux GT3 proviennent du guide officiel et sont vérifiés par empreinte. ODL référence les gabarits et l'utilisateur les importe localement.

Le validateur officiel LibreCorsa a accepté le paquet installé en dossier isolé. Les manifestes Steam lus pendant la recette indiquent les builds LMU 27233001, Rally 26756580, EVO 27201243 et AMS2 25391793.

Les journaux sous `E:/OpenDarkLivery/Development/qualification` couvrent les profils de jeu (`tests-v1-2d-final.trx`), la configuration AMS2 du McLaren (`tests-v1-2d-complement.trx`), les réouvertures V6 de la Peugeot et de la Mazda (`tests-v1-2d-v6-et-guides.trx`) et la relance réussie des six guides (`tests-v1-2d-six-guides.trx`). Le projet Rally V6 est dans `V1-2D-V6/ODL-Recette-306.odl`. Les preuves LibreCorsa sont dans `V1-2D-tests`, et celles de la Mazda dans `V1-2D-validations`.

## Choisir la cible depuis Installer la livrée

- **AMS2.** Dans **Installer la livrée** ou **Options du jeu**, importer ou coller une capture du sélecteur avec `-showLiveryIDs`. Vérifier les cartes proposées, enregistrer le lot puis cliquer sur la vignette voulue. Les personnalisations actives sont signalées d’après le XML de la voiture. [Instructions Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/page-87)
- **LMU, Rally et iRacing.** La destination vérifiée est affichée dans le dialogue d’installation. Le dossier peut être choisi sur place. **Options du jeu** rassemble l’identifiant pilote ou équipe iRacing et les paramètres Rally. Pour **AC EVO**, le même bouton permet d’associer un SavedCar compatible. **LibreCorsa** affiche le dossier des mods détecté et conserve l’export ZIP.

### ODL-AMS2-LIVERY-SELECTOR-001

ODL utilise `/api/list/liveries` et `/api/version` du serveur déjà installé, lancé temporairement en mode local avec une configuration isolée. Le bouton d’actualisation renouvelle le cache par build du jeu. Lorsque le serveur est indisponible, le bouton consacré au catalogue communautaire permet de consulter son export JSON. Le cache conserve la source, la date de récupération, le build et la version du jeu, ainsi que les versions annoncées par le serveur le cas échéant. Le dépôt du projet référence ces sources. [Points d’accès](https://ams2.enum.gg/docs/api/endpoints) · [Liste communautaire](https://ams2.enum.gg/docs/id/liveries) · [Dépôt de référence](https://github.com/enum-gg/ams2-server-docs)

Le relevé direct pour Steam `25391793` (jeu `1.6.9.96`) et serveur Steam `25461454` (protocole `99`) donne douze entrées pour l’Oreca 07 LMP2, véhicule `-484149203`. Sa destination installée est `Vehicles/Textures/CustomLiveries/Overrides/oreca_07/oreca_07.xml`. L’Oreca 07 LMP2 Gen1 porte l’identifiant `440916666` et dispose de six entrées. Les identifiants et libellés de ces deux variantes concordent avec l’export communautaire. ODL relève le numéro de course lorsqu’il figure explicitement dans le libellé. L’API ne fournit aucune miniature officielle. Sa version de protocole et le build Steam du jeu sont relevés séparément. La correspondance nom–slot se confirme dans le jeu avant l’écriture.

#### Rectification après le NO-GO

Les fichiers `oreca_07.crd` et `oreca_07_g1.crd` distinguent LMP2 et LMP2 Gen1. La capture du propriétaire rassemble les six numéros du groupe Gen1. Les identifiants affichés dans le jeu sont différents des identifiants de l’API du serveur sur ce groupe. ODL n’utilise aucun décalage global pour en déduire les correspondances de la LMP2 IMSA.

| Numéro de course Gen1 | ID lu dans AMS2 | ID de la référence serveur |
| --- | --- | --- |
| 15 | 51 | 50 |
| 22 | 52 | 51 |
| 35 | 53 | 52 |
| 47 | 54 | 53 |
| 50 | 55 | 54 |
| 62 | 56 | 55 |

Le projet PX utilise la LMP2 IMSA, pour laquelle le relevé direct du serveur indique les libellés `Oreca 07 #20 (IMSA 2024)` à l’ID serveur 55 et `Oreca 07 #74 (IMSA 2024)` à l’ID serveur 58. Le XML actif du jeu nomme les deux remplacements `OpenDarkLivery 55` et `OpenDarkLivery 58`. Ces libellés de personnalisation indiquent les remplacements en place. Les correspondances des livrées d’origine de la LMP2 IMSA doivent être relevées dans cette catégorie. [Option d’affichage des IDs](https://forum.reizastudios.com/threads/new-custom-livery-system-ams2-v1-0-6-2.14468/)

Le serveur et son miroir communautaire restent consultables comme références techniques. Les anciennes validations fondées sur leurs libellés ne sont plus utilisées pour autoriser une installation. Les nouveaux relevés sont enregistrés pour le build et la variante du jeu. L’écriture vérifie ce relevé une seconde fois après confirmation. Le slot 54 reste restauré, PX est préservée sur le 55 et la personnalisation présente sur le 58 est conservée.

Le jeu installé contient `Pakfiles/GUIVEHICLEIMAGES.bff`, signalé comme archive des aperçus par la communauté. Une capture du sélecteur avec identifiants visibles permet de réunir l’image et son ID dans la même preuve. Les aperçus DDS personnalisés référencés dans le XML sont lus localement lorsqu’ils sont utilisables. Les captures et vignettes restent dans le profil local. La reconnaissance automatique de texte n’est pas utilisée pour valider un identifiant. [Discussion sur l’archive des aperçus](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/page-5)

### ODL-AMS2-LIVERY-SELECTOR-002

1. Afficher les ID dans AMS2 et ouvrir les livrées du modèle et de la catégorie du projet. Dans ODL, ouvrir le relevé, puis choisir un PNG ou un JPEG ou coller une image avec **Ctrl+V**. On peut ajouter plusieurs pages au même lot, jusqu’à 48 cartes.
2. Comparer les ID agrandis aux champs modifiables. ODL repère le texte blanc « ID » à droite des vignettes, en haut ou en bas, puis lit les chiffres et découpe les images avec SkiaSharp. Si un marquage manque, utiliser **Cadrer une vignette manuellement**. La saisie directe reste disponible.
3. Corriger les erreurs et retirer les doublons. Chaque lecture incertaine ou modifiée demande de cocher **ID vérifié** sur sa carte. Une correction annule la confirmation précédente. Vérifier la variante et le build, puis enregistrer le lot. Pour l’Oreca 07 du build `25391793` en version `1.6.9.96`, une page limitée aux six ID 51 à 56 nécessite un numéro de course qui distingue l’IMSA de la Gen1.
4. Cliquer sur une vignette vérifiée pour sélectionner le slot. L’installation reste une action séparée. Le relevé conserve l’identifiant du véhicule, sa variante, le build, la version, les empreintes des captures et les miniatures dans le dossier local `ams2-releves` du profil. Les images du relevé restent hors de Git. Aucun service distant ne participe à la lecture des captures.

## Contrôle rapide à effectuer sur le Bureau 2

Ouvrir le raccourci Bureau **OpenDarkLivery**. Il pointe vers le lanceur qui résout la Release canonique sur E:. Dans **Extensions**, laisser **Studio 3D** désactivé pour la recette 2D.

Dans ODL, sélectionner le modèle exact, importer son gabarit officiel et ouvrir l'atelier. Poser un aplat, une forme asymétrique peinte au pinceau, un logo et un numéro distinctif. Le motif doit rester reconnaissable à l'avant, à l'arrière et sur les deux flancs. Ranger les éléments dans les calques/groupes et conserver les protections. Enregistrer et rouvrir le projet, puis contrôler **Texture finale**. Faire pivoter le guide pour contrôler le placement, puis comparer les pixels de sortie à ceux obtenus avant rotation. Dans **Préflight**, confirmer la résolution, le véhicule, le canal alpha et les cartes éventuelles. Le filaire, les repères et les calques de travail exclus doivent disparaître de la sortie.

Pour les recettes actives ci-dessous, fermer le simulateur avant **Installer**. Contrôler le dossier, la plaque, l'identifiant ou le slot dans la boîte de confirmation. Si la destination contient une livrée à conserver, relever le chemin de sauvegarde avant de lancer le jeu. Après vérification, **Restaurer une version** remet les contenus précédents lorsque nécessaire. Pour attester le rendu dans ODL, ouvrir **Livrée → Guide de création** et consigner **Je vois ma livrée**, avec la version du jeu et une capture.

1. **LMU.** Depuis **Teams → Liveries → Apply to a New Car**, choisir la Porsche 911 RSR-19 GTE puis **Reload** dans le showroom. Vérifier la peinture et les matériaux. La recette locale s'arrête dans le showroom avant toute publication. [Guide Studio 397](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate)
2. **Rally.** Sélectionner la **Peugeot 306 II Maxi Kit Car**, puis la livrée par son nom. Vérifier le garage et le départ d'une spéciale locale, en contrôlant les vitrages si leur texture a été jointe. [Guide du jeu installé](https://support.505games.com/hc/en/assetto-corsa-rally/articles/assetto-corsa-rally-0-6-update-steam-6)
3. **EVO.** Enregistrer une Porsche 911 GT3 Cup sur une base de course unie dans **Mes voitures**. Dans ODL, associer cette sauvegarde dans **Options du jeu**. Après transfert, rouvrir cette même voiture dans le garage et sélectionner sa livrée externe. Vérifier les bords et les reflets. [Gabarits Kunos](https://drive.google.com/drive/folders/1_Chr0B0DqgzDfcXlbS4mKDclIcsZbxpF)
4. **AMS2.** Sélectionner **GT3 Gen 2 → Mercedes-AMG GT3 Evo → slot 54**, ou le slot exact choisi dans ODL s'il diffère. Vérifier la miniature et la carrosserie en showroom. Le numéro affiché sur la livrée peut différer de l'identifiant du slot. [Instructions Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/)
5. **iRacing.** Lancer une session d'essai avec la Global Mazda MX-5 Cup et le compte correspondant au TGA. Si nécessaire, recharger les peintures avec **Ctrl+R**. Pour une livrée à numéro peint, activer **Hide Car Numbers**. Examiner la peinture et les reflets avec la carte spéculaire jointe. [Aide iRacing](https://support.iracing.com/support/solutions/articles/31000133480-how-do-i-custom-paint-my-iracing-cars-)
6. **LibreCorsa.** Dans l'application **Desktop**, utiliser **Mods** pour importer le ZIP si le paquet a été exporté vers un dossier de travail. Après une installation via ODL, relancer le jeu pour actualiser les mods. Choisir **LC-LMDH** et le nom de la livrée dans le garage. Examiner les cinq vues, notamment l'aileron et les zones de raccord de projection. [Installation et mode hors ligne](https://docs.librecorsa.org/playing/downloads/)

Le pilote de fenêtres Windows a échoué à l'initialisation pendant ce lot. Les observations antérieures et les transferts isolés servent de preuves aux étapes qu'ils couvrent. Les trois affichages restants en jeu conditionnent la clôture de la recette.

## Reprise après ODL-EXTENSION-STUDIO-3D-001

Le journal `E:/OpenDarkLivery/Development/qualification/studio3d-extension.trx` couvre les six exporteurs, l'interrupteur du Studio 3D et la réouverture d'un projet V6 contenant le modèle de la Porsche 963. Avec le Studio désactivé, le canevas UV occupe la zone de travail. Le test compare la texture avec débordement UV avant et après activation et contrôle l'empreinte du modèle incorporé à la réouverture.

La Release canonique sur E: correspond à l'assembly SHA-256 `4E448C4413CA3C999CC87CDC02DB44BD06E50790D5DE2B4A744849BFA8E07401`. Le marqueur actif est unique et la précédente Release est dans `E:/OpenDarkLivery/Recovery`. Le chemin du raccourci et son profil ont été vérifiés. Au lancement automatisé, la session a indiqué le Bureau 1 et l'ouverture a été interrompue.

- **EVO.** Les deux Porsche Cup sauvegardées localement utilisent une finition de présentation. Enregistrer une Porsche Cup en livrée unie dans **Mes voitures**, puis reprendre la procédure EVO ci-dessus.
- **iRacing.** Le contrôle local ne trouve pas le dossier de peintures iRacing ni d'installation déclarée. La recette attend un client initialisé, un compte et une session avec la Mazda.
- **LibreCorsa.** Le contrôle local ne trouve pas le dossier de mods de LibreCorsa Desktop. La recette attend l'ouverture du client Desktop et l'import du ZIP de la Porsche 963.

## Situation réelle du 10 décembre 2026

Le raccourci Bureau a ouvert la Release canonique sur le Bureau 2 de PC-GAMING. La fenêtre répond dans la session Windows du Bureau. L'empreinte de l'assembly chargé correspond à celle de la Release ci-dessus. La qualification s'appuie sur les dossiers et projets déjà vérifiés.

- **Assetto Corsa EVO.** Ouvrir `E:/OpenDarkLivery/Development/qualification/ODL-V1-030/natif-final/Porsche-Cup-Kunos-UV.odl`. Dans le jeu, enregistrer une Porsche 911 GT3 Cup (992) en livrée de course unie dans **Mes voitures**. Fermer le jeu, associer cette sauvegarde dans **Options du jeu**, puis utiliser **Préflight** et **Installer**. Relancer le jeu et contrôler cette même voiture. Les deux sauvegardes actuelles utilisent une finition de présentation.
- **iRacing.** Quand le client est disponible, ouvrir la livrée Mazda préparée dans `ODL-V1-031/recette-finale` sous le dossier de qualification. Saisir le véritable Customer ID dans **Options du jeu**, lancer le préflight et installer dans le dossier Mazda créé par iRacing. Vérifier la peinture dans une session d'essai avec la Global Mazda MX-5 Cup.
- **LibreCorsa.** Quand LibreCorsa Desktop est disponible, importer [le ZIP de la Porsche 963](../artifacts/librecorsa-002/projetopendarkli.963nuitboral-15518114.zip) depuis **Mods**. Sélectionner la **LC-LMDH** et la livrée **963 Nuit Boréale** dans le garage. Le ZIP existant suffit pour la recette.
