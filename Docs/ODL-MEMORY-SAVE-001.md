# ODL-MEMORY-SAVE-001 · Sauvegarde V6 en atelier 2D

PC-GAMING · 15 décembre 2026 · Branche `checkpoint/odl-v1-stabilisation-001` · base `4efd8eb6543e029fbe4917a239a5760bbca57a74` et modifications locales.

## Protection de la Peugeot

Le dossier local `E:\OpenDarkLivery\Recovery\ODL-MEMORY-SAVE-001` contient deux projets indépendants et une notice.

- `20261215-180344-PX-Rally-Legends-306-Maxi.odl` est une copie exacte de la version enregistrée. SHA-256 `9F73C902FF1A13055EBD34328878C7908A7031DF4C7E0BA9B083E3AC8117CC85`.
- `Reconstitution-182007.odl` réapplique les deux réglages observés à 18 h 20, le calque actif et la visibilité à l’export du guide officiel. La date de modification a changé. La comparaison de document.json est cohérente avec ces différences. Réouverture V6 vérifiée, rendu avant et après identique. SHA-256 du fichier `EC66436A0ABE04046FA0C0332A35EAFFAA4F0F34770A51ACB48D32FBFFD302DE`.

Le processus Peugeot précédemment observé n’était plus accessible lors de la mise à l’abri. Le profil de récupération était vide. La reconstitution ne prouve pas l’état d’éventuelles modifications ultérieures. Aucun processus personnel fermé, aucun original remplacé.

## Origine du refus

La Peugeot 4 096 × 4 096 compte 194 formes et 217 nœuds avec la hiérarchie. Les 133 rasters distincts représentent 199 283 504 octets bruts, répartis en 136 blocs. L’ancien calcul de capture demandait deux fois ce volume et 8 Mio de travail, soit exactement **388,1 Mio**. Cette estimation précédait les allocations. Le contrôle de relecture de l’archive imputait également trois fois le volume ZIP décompressé, environ 582 Mio au total. Ces montants correspondent à deux étapes et ne s’additionnent pas.

Le budget initial prenait la plus petite marge entre la RAM disponible et la moitié de la capacité GC/physique diminuée du maximum des octets privés, du jeu de travail et du tas managé. Il gardait la moitié de cette marge et déduisait les réservations concurrentes. Si la RAM était le facteur limitant et qu’aucune réservation tierce n’était en cours, **269,6 Mio** correspondraient à environ **539,2 Mio** libres. Aucun relevé simultané ne permet de trancher entre ces causes.

Le relevé postérieur à l’incident donnait 32 565 172 Kio physiques, 3 502 Mio disponibles et 46 039 191 552 octets engagés sur 51 600 347 136. Les 732 545 024 octets privés et 782 360 576 résidents observés concernaient une fenêtre Audi. La mesure sur le banc .NET 10 donne un GC station de travail, une capacité de 33 346 736 128 octets et un seuil de charge haute de 30 012 062 515 octets.

## Changements

- [Mémoire Windows](../Preparation/ODG-Reprise/Core/WindowsMemoryInfo.cs) retient la plus petite disponibilité physique, d’engagement pour le processus et d’espace virtuel. [Le budget](../Preparation/ODG-Reprise/Core/RasterMemoryBudget.cs) conserve la réserve de sécurité, le contrôle du processus et les réservations concurrentes.
- [Capture et restauration](../Preparation/ODG-Reprise/Core/Persistence/OdlGraphMapper.cs) distinguent les pixels immuables déjà détenus, les décodages nécessaires et la structure. L’admission initiale de la Peugeot passe à environ **8,9 Mio**. Cette estimation couvre la préparation de l’instantané. Le total alloué au fil d’une sauvegarde et le pic résident sont des mesures différentes. La limite fixe de 10 000 objets du chemin V6 a été retirée. Les vérifications de profondeur, de cohérence et de taille représentable restent actives.
- [Blocs RGBA](../Preparation/ODG-Reprise/Core/Persistence/OdlRawBlocks.cs) et [archive](../Preparation/ODG-Reprise/Core/Persistence/OdlArchive.cs) écrivent les tranches directement dans le ZIP, dédupliquent par empreinte et contrôlent les octets relus par segments de 81 920 octets. L’ouverture ordinaire remplit le tableau de destination et vérifie chaque bloc. Le contrôle de sauvegarde peut réutiliser les pixels gelés et les données compressées déjà vérifiées. JSON, certaines sources encodées et le tampon RGBA contigu restent en mémoire.
- [Écriture transactionnelle](../Preparation/ODG-Reprise/Core/Persistence/OdlFileStore.cs) conserve la vérification des empreintes, le fichier temporaire voisin, le vidage disque, la relecture et le remplacement avec secours. Une limite mémoire reste identifiable par l’interface. Les écritures concurrentes divergentes sont refusées.
- [Récupération](../Preparation/ODG-Reprise/MainWindow.ProjectRecovery.cs) réutilise la capture progressive. Sur pression mémoire, ODL abandonne les références de prévisualisation UV, vide les deux caches de bitmaps et demande à Skia une purge. La récupération en arrière-plan peut réessayer après 30 secondes si elle manque de mémoire. Le point précédent subsiste jusqu’au remplacement. Une saturation persistante peut empêcher la création du nouveau point. Garder la fenêtre ouverte, libérer de la mémoire, puis réessayer.
- [Rendu interne](../Preparation/ODG-Reprise/Services/RasterExportScene.cs) et [décodage associé](../Preparation/ODG-Reprise/Services/LiveryTextures.cs) remplacent le plafond de 6 144 pixels par la taille représentable du tableau et le budget de travail. Les restrictions spécifiques des gabarits et formats de jeu restent en place.

## Qualification

La DLL 2D testée a pour SHA-256 `35A6E1E24573F3B7A2BBAFF255B92FF0C3A67A60115EB84E790AA3E6DF0B7785` et pour MVID `549c22c9224445b8b1f9b5b31c35dcdd`. Compilation produit sans avertissement. Le banc de référence conserve un avertissement CS9113 de paramètre inutilisé. La matrice des 568 noms concorde exactement avec celle de Q2B.

| Campagne | Résultat et preuve locale |
|---|---|
| Référence 2D | 568 réussites, 0 échec, 0 ignoré dans `definitive.trx`. |
| Conditions actives | 41 noms de référence réussis sur 41. Les 43 exécutions sont dans `conditionnelles.csv`, les TRX dans `applicables`, `conditions` et `reprises`. |
| Q1 | 42 contrôles réussis, `Q1/tests.log`. |
| Q2B | 18 transactions pilotes, trois par simulateur dans les cibles de test AC, AMS2, EVO, LMU, PMR et Rally. Les contrôles Persistence, UX et UI couvrent aussi historique, détachement, assemblage 4K, annulation et reprise. Voir `Q2/*.log`. Aucune observation en jeu revendiquée. |
| Refus et intégrité | `atelier/Guards.log` et `repeat/Guards.log`. Un budget de 1 octet provoque un refus contrôlé. L’empreinte sur disque et le point précédent sont intacts, le document reste modifié. Reprise réussie à 269,6 Mio. Un octet RGBA altéré dans un ZIP réécrit est refusé à l’ouverture normale et à la vérification avec instantané. |
| Récupération automatique | `timer/Retry.log`. Après un échec injecté sur une copie modifiée, le point précédent est conservé. Le minuteur natif de 30 secondes est actif. Le point actualisé est relu et comparé en 38,283 s, contrôle graphique compris. L’original de test est inchangé. |

**Écarts et reprises.** La première exécution de cas15 a rencontré un budget nul sous forte charge simultanée. Le contrôle a abouti après la fin des charges 8K et PSD/XCF, sans relèvement du budget. Pour cas561, la première configuration ne plaçait pas la carte de matériaux à côté du PSD. La reprise utilise le couple PSD et carte région d’origine. Les deux traces d’échec subsistent. Les problèmes de chemins, de temporisation du double clic, de gabarit McLaren et de plafond de rendu observés sur les fabrications antérieures sont conservés dans les journaux parents et exclus des décomptes de la DLL finale.

Le premier banc 8K de cette DLL, en concurrence avec plusieurs autres processus de qualification, a réussi quatre cycles puis la sauvegarde du cinquième. La relecture a été refusée à **252,2 Mio** pour **446,2 Mio** de données à reconstituer. Après libération des autres bancs, le même fichier V6 a été relu avec le titre du cycle 5 et une empreinte de rendu identique aux quatre cycles précédents. Le premier repère était recouvert par le raster. La nouvelle série isolée le place devant l’image pour rendre le déplacement visible dans les SHA-256. Aucune dérogation au budget 8K.

## Mesures et portée

[Mesures par cycle](ODL-MEMORY-SAVE-001-cycles.csv) · [Rétention après collecte](ODL-MEMORY-SAVE-001-retention.csv) · [Banc de reproduction](../Qualification/V1-2D/MemorySave/Invoke-MemorySave.ps1)

Chaque ligne regroupe vingt ouvertures, modifications, sauvegardes, libérations et relectures sur copies. Le test exige à chaque fois une archive V6, les propriétés contrôlées et le SHA-256 du rendu RGBA identique avant et après sauvegarde. La dernière colonne compte les empreintes **distinctes entre cycles**. Les durées en ms portent sur la sauvegarde. Les volumes en Mio sont les allocations managées cumulées moyennes par enregistrement, le maximum d’octets privés échantillonné aux fins de cycle et les tas managés après collecte. Les colonnes non instrumentées restent vides.

| Série | Cycles | Moy. ms | Max. ms | Alloué | Privé max. | Tas au 5e | Tas au 20e | SHA distincts |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Peugeot | 20 | 2530 | 3506 | 35,45 | 1983,34 | 42,43 | 42,42 | 20 |
| Oreca | 20 | 685 | 1229 | 16,45 | 945,1 | 41,47 | 41,42 | 20 |
| Porsche | 20 | 414 | 640 | 24,1 | 1023,46 | 42,01 | 43,04 | 20 |
| Clones128 | 20 | 2344 | 3103 | 65,49 | 2004,61 | 42,63 | 46,69 | 20 |
| Clones256 | 20 | 2520 | 3434 | 94,32 | 2023,66 | 47,29 | 43,22 | 20 |
| Multi | 20 | 2475 | 3351 | 34,45 | 2039,07 | 52,69 | 50,71 | 20 |
| Tabs | 20 | 2451 | 3066 | — | — | 52,02 | 51,92 | 20 |
| Raster8K | 20 | 2153 | 2543 | 34,85 | 5421,53 | 42,67 | 42,7 | 20 |

Peugeot et Tabs imposent le budget de 269,6 Mio pendant la sauvegarde. Clones128 et Clones256 ajoutent des clones liés à un repère vectoriel sur la Peugeot. Multi maintient une Porsche ouverte en mémoire. Tabs garde la Porsche dans un atelier et ouvre puis ferme réellement vingt onglets Peugeot. Un minuteur du répartiteur à 50 ms a produit au moins 33 passages par sauvegarde, avec un écart maximal de 133 ms en incluant les extrémités. Cette observation ne mesure pas toutes les interactions ni la durée d’un rendu 8K. Raster8K associe une ressource RGBA synthétique de 8 192 × 8 192 pixels (256 Mio) à la Peugeot et demande un rendu complet à cette résolution. Le gabarit du jeu reste le 4K officiel.

Aux cycles 5, 10, 15 et 20, le banc seul force la collecte pour rechercher les références survivantes. Les séries documentaires contrôlent la référence faible du document du cycle échantillonné. Tabs contrôle toutes les références accumulées. La mémoire privée inclut le GC, les allocateurs natifs, les bibliothèques et les réserves du processus. La soustraction du GC engagé ne permet pas de mesurer exactement les allocations natives. Les maxima de fin de cycle ne sont pas des pics continus. Les temps dépendent de la concurrence des autres recettes.

**Rétention.** Les 32 observations après collecte retrouvent zéro document témoin retenu. La série 8K oscille entre 42,55 et 42,73 Mio managés aux contrôles. Sur les 124 échantillons Windows de cette série isolée, le maximum privé observé est de 6 326 194 176 octets et le minimum physique disponible de 3 037 Mio. Après collecte aux cycles 5, 10, 15 et 20, le processus conserve respectivement 4 662, 4 131, 4 883 et 3 888 Mio privés. Les 256 clones présentent une hausse des octets privés après collecte de 1 324 à 1 801 Mio malgré un tas managé en baisse. Cette série seule ne permet ni d’isoler une fuite native ni de garantir une stabilité à long terme. Surveiller ce point en usage prolongé.

**Caches.** La sonde `cacheProbe/Caches.log` observe la Porsche puis la Peugeot en onglet. Le cache d’images des contrôles Avalonia passe de 4 bitmaps (28 377 088 octets) à 137 (227 660 592 octets). La différence de 199 283 504 octets correspond aux pixels bruts de la Peugeot et quantifie une représentation native supplémentaire pour l’affichage. La purge libère les références sans détruire un bitmap en cours de dessin. Les compteurs retombent à zéro et le rendu reconstruit avec 132 bitmaps a la même empreinte. Après fermeture et collecte, zéro bitmap dans les deux tables inspectées. Skia signale 443 836 octets pour les polices avant purge et zéro juste après. Son compteur global de ressources et le cache des tuiles de peinture restent à zéro pendant cette sonde. Ce périmètre ne couvre pas toute la mémoire GPU. La mémoire privée du processus ne redescend pas instantanément lors de la purge.

Le manifeste local `validation/SHA256.txt` couvre les journaux, les TRX et les mesures de la fabrication retenue. Les sorties de travail et copies de qualification volumineuses ont été supprimées. Le banc isolé réutilisé occupe 832,7 Mio et les preuves finales environ 1,7 Mio.

## Installation et reproduction

Le Bureau vise `C:\Dev\OpenDarkLivery\LocalData\Launch-OpenDarkLivery.exe`. Le relais associé aux documents est `LocalData\OpenDocument\app\OpenDarkLivery.Document.exe`. La DLL canonique observée dans `desktop-runtime\release-acf90c1deff147cded3136af809a14eebf09c713a6d6e8e74fa462fd89b72147` porte la version `1.0.0-stabilisation001+203442ae1ed5c79c156b7d0dffa086009e76736f.local`, MVID `23fa0fc1ff304bc581beb801b41022cb` et SHA-256 `097EDE21A97A7C2019371C03F32EF999997A1314DD783128AA31EA02C29357D0`. La cible de lancement et la source canonique présentent chacune 102 concordances sur 102 avec la colonne Candidate de `ODL-PERFORMANCE-CLONES-001/versions.csv`. Le secours antérieur aux optimisations concorde à 102 sur 102 avec Reference. Aucun essai de remplacement en direct.

**La correction reste sur le banc.** Le code de la candidate contient Q2B. Sa promotion reste soumise au verdict Q2C et à la protection des éventuelles modifications personnelles encore ouvertes. Le raccourci Bureau continue donc à utiliser le comportement initial. Q2C et ses installations temporaires, la 3D et AutoMesh sont restés intacts. Aucun commit ni push.

Le répertoire des preuves est `E:\OpenDarkLivery\Development\qualification\ODL-MEMORY-SAVE-001\validation`. Le banc réutilise le dossier frère `run`. Le lanceur PowerShell attend Runtime (dossier de cette fabrication), Sha256 (empreinte ci-dessus), Output (dossier neuf) et les chemins Peugeot, Porsche et Oreca. Il enchaîne les séries sans concurrence. Les répertoires de profil et de test sont distincts des originaux. Les données personnelles restent hors dépôt.

