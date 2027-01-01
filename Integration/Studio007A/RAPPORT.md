# OpenDarkLivery · Studio 3D · 007A

**Candidate locale de développement qualifiée sur deux couples maillage–atlas.** Le produit est l’application OpenDarkLivery .NET 10 et Avalonia. Le laboratoire 006B2, version 0.6.3, conserve son propre exécutable et ses preuves. Aucune promotion de Release.

[Lancer la candidate](Lancer-007A.cmd) · [12 captures réelles](file:///E:/OpenDarkLivery/Development/qualification/Integration007A/preuves/Captures.html) · [Mesures de la fenêtre](file:///E:/OpenDarkLivery/Development/qualification/Integration007A/preuves/mesures.json) · [Contrôles des fichiers](file:///E:/OpenDarkLivery/Development/qualification/Integration007A/preuves/verification.json) · [Ressources et licences](RESSOURCES.md)

## Essayer la candidate

1. Lancer `Lancer-007A.cmd`. Sur l’accueil, ouvrir **Zhonghua Zidantou** ou **Formula K** sous **Studio 3D · 007A**. Pour examiner les essais, ouvrir avec **Ctrl+O** le [projet Zhonghua](file:///E:/OpenDarkLivery/Development/qualification/Integration007A/preuves/zhonghua.odl) ou le [projet Formula K](file:///E:/OpenDarkLivery/Development/qualification/Integration007A/preuves/formula.odl). Enregistrer les modifications sous un autre nom pour conserver les témoins.
2. Glisser sur la voiture pour tourner, utiliser la molette pour zoomer ou choisir un cadrage. La séparation est déplaçable. **2D seule** libère le canevas. Un clic sur la peinture identifie la pièce, la face, les UV et le pixel de l’atlas. **Alt + clic** sur un point UV à couverture unique vise la surface en retour.
3. Dessiner ou sélectionner un objet éditable dans **Décoration**. Les modifications du canevas actualisent la texture après regroupement des événements. Sélectionner la cible sur la voiture. Régler la largeur en mètres, l’angle et, si nécessaire, la perspective. **Projeter** ajoute un calque dérivé. **Ctrl+Z** le retire et préserve le dessin. La source conserve sa visibilité 2D et participe au composite. Pour une projection seule, isoler la source sur un calque personnel et en gérer la visibilité.
4. Modifier le graphisme, choisir sa source ou la copie projetée, puis **Recalculer**. Avec plusieurs projections de la même source, sélectionner la copie désirée. L’action sur la source seule vise sa dernière recette encore présente. Chaque recalcul est annulable.
5. **Texture finale** affiche le composite protégé avant compression. Utiliser **DDS** dans la barre du Studio pour enregistrer au format du véhicule, dans un dossier de travail. Aucune installation automatique dans un simulateur. Les outils 2D d’ODL restent ceux de l’application.

La 306 Maxi s’ouvre par la voie ordinaire des projets ACR. Elle conserve son atelier 2D sur 4 096². Aucun substitut géométrique ne lui est associé.

## Architecture retenue

| Composant examiné | Décision 007A et conséquence |
| --- | --- |
| Avalonia et moteur documentaire ODL | Conserver la fenêtre, les onglets, les outils de dessin, textes, Bézier, groupes, clones liés, calques, ressources, palettes, historique, import et export. Les actions s’exécutent sur le document actif dans MainWindow. |
| OpenGL historique ODL | Conserver les sources de LiveryPreviewControl, LiveryGpuSurface, ShowroomGpuBackend, le picking et le repli logiciel. Ces contrôles s’appuient sur LiveryObjMesh et leurs ressources de rendu. Adapter les matériaux PBR, l’éclairage, les transformations et les UV des GLB demanderait un second contrôle de fidélité. Ce chemin n’a pas été chronométré en concurrence avec Three.js. |
| Three.js de 006B2 | Retenir sa scène GLTFLoader, OrbitControls, ses finitions, deux environnements EXR, ses sept vues, sa sélection et son contrôle GPU. Un contrôleur WebView2 enfant est positionné par un contrôle Avalonia. Les outils et menus restent natifs. Le recours à WebView2 rend cette version spécifique à Windows. |
| Noyaux du laboratoire | Réutiliser les bibliothèques cpu.dll et perspective.dll, le code OpenMP, le pilote OpenCL et projection.cl, les fonctions de visibilité, de raccord, de protection et d’encodage DDS. Le noyau OpenCL manquait dans le paquet 006B2. Le fichier du lot 003A a été repris après vérification de l’identité du pilote et de la DLL CPU. |
| Adaptateurs | Des messages typés échangent pose, impact, coordonnées et texture entre C# et la vue. Un processus Python embarqué par atelier reçoit les demandes de calcul par entrée standard et répond en JSON. Le service du laboratoire est importé comme bibliothèque. Aucun serveur HTTP, fenêtre Electron ou éditeur vectoriel du laboratoire n’est lancé. |
| Importateurs | Le chargeur GLB rend les scènes complètes qualifiées. Le lecteur KN5 et le convertisseur sont disponibles hors interface pour vérifier des profils locaux. Le chemin du lecteur MIT a été adapté au rangement de la candidate. L’import arbitraire et la promotion automatique d’un véhicule ne sont pas exposés. |

Le choix du rendu réduit les différences avec les preuves de 006B2. Le contrôle utilise une origine virtuelle locale, refuse les navigations externes, les nouvelles fenêtres et les permissions, et ne publie aucun objet natif JavaScript. Le dossier Web contient les ressources de la vue. Les calculs restent hors du processus Web. WebView2 et les calculs ont leurs propres ressources de session. Le moteur de calcul est lancé à la première demande. Une erreur de vue laisse l’éditeur 2D disponible.

Le chemin de modification passe par StateChanged, un regroupement de 175 ms, CaptureLiveryPaint et un masque de protection réappliqué avant le transfert. Une seule texture complète est en vol. Le SHA-256 évite un transfert identique. Un PNG est décodé dans la vue, transféré à la texture WebGL et acquitté. Les tuiles du laboratoire restent une piste d’optimisation. Les calculs de projection utilisent la scène raster de sélection d’ODL, à 1 024 pixels sur son grand côté. Cette résolution affecte le cache dérivé. Le dessin éditable conserve sa géométrie native.

## Document commun et décision sur le format

**Aucun changement du format ODL.** Les témoins utilisent le schéma 3 choisi par le sérialiseur existant pour ce contenu. Les projets V6 ont été chargés et réécrits en mémoire sans migration imposée. L’archive contient la source vectorielle, le calque image de projection, le modèle, le canal confirmé, le guide et la protection. Les cartes techniques restent séparées.

La recette version 1 est externe au fichier, dans `Utilisateur007A/Projections/<document>/<image>.json` sous la racine de qualification. Elle lie les identifiants du document, de la source et du cache aux empreintes du modèle, de l’atlas, du masque et de la source rendue. Elle conserve point, face, nœud, direction, coordonnées UV, axe vertical, origine, focale, perspective, dimensions, angle et résultat du calcul. Le masque de couverture et les identifiants de profil font partie de la vérification. La visibilité des triangles est recalculée par le moteur. Les deux exemples ont leur recette dans le profil isolé et une copie lisible dans le dossier des preuves.

**Limite de portabilité.** Sur une autre machine, l’archive seule garde la source et l’image. Pour recalculer, il faut aussi le profil correspondant et la recette. Une copie de cache ayant reçu des transformations manuelles peut être remplacée à son emplacement d’origine pendant le recalcul. La saisie de nouveaux masques de projection et la propagation automatique de chaque édition restent à transférer. Le format à étudier serait une collection de relations source–projecteurs–masques versionnées, avec repli sur le cache et conservation des liens lors des copies et suppressions. Soumettre son schéma, les règles de migration et les essais de lecture V6 à validation avant d’écrire une telle extension.

## Qualification des surfaces et des protections

| Observation | Zhonghua Zidantou | Formula K |
| --- | --- | --- |
| Couple et matériau | zhonghua.glb + base.dds, EXT_BODY | formula.glb + SkinBase.dds, RT_Skin |
| Scène d’origine hors sol de la vue | 225 458 triangles | 63 576 triangles |
| Surface peignable | 32 138 triangles | 10 161 triangles |
| Contrôle 3D → UV → 3D | EXT_BODY_1, face 22 381 | Geometry34_SUB3, face 4 866 |
| Coordonnées mesurées | 0,119612 / 0,518219 | 0,690793 / 0,867016 |
| Écart numérique au retour | 7,18 × 10⁻¹⁶ m | 1,04 × 10⁻¹⁵ m |
| Format local | BODY_D.dds, BGRA8, 1 024² | SkinBase.dds, BC3, 2 048² |
| Pixels protégés au niveau principal | 612 240 | 1 568 799 |
| Changements dans la protection | 0 | 0 |
| Pixels modifiés sur le DDS décodé | 43 297 | 55 613 |
| Alpha conservé | Canal BGRA entier | Blocs alpha identiques sur les 7 niveaux |
| Lecture de la texture GPU | 4 194 304 octets, 0 écart | 16 777 216 octets, 0 écart |

**Provenance mesurée** sur les deux révisions KN5 locales. Relecture indépendante avec l’importateur du laboratoire, contrôle du slot txDiffuse, de la diffuse et des empreintes. Zéro divergence de positions, normales, indices et UV entre les surfaces KN5 et les exports de contrôle. Les données de ces exports ont ensuite été comparées à celles des GLB complets chargés par ODL, tangentes et chaînes de transformations incluses. Le nom EXT_BODY_1 est l’alias dans la scène Three.js de la surface EXT_BODY. Les profils et empreintes complètes figurent dans [verification.json](file:///E:/OpenDarkLivery/Development/qualification/Integration007A/preuves/verification.json).

Le canal est TEXCOORD_0. Le moteur reprend la tuile verticale du profil et ramène la coordonnée V à l’atlas image. La première intersection visible est retenue sur le matériau autorisé. Le parcours inverse emploie les coordonnées barycentriques et refuse les solutions multiples. Les zones vides et superposées sont protégées. Les quatre objets d’essuie-glace sont exclus pour la Zhonghua. Seuls Geometry33_SUB2, Geometry35_SUB2, polymsh_extracted_SUB2 et Geometry34_SUB3 sont retenus pour la Formula K. Les contrôles de retour concernent les points indiqués, sans extrapolation de précision physique à toutes les pièces.

Le contrôle relit l’en-tête, les pixels protégés et l’alpha des DDS produits. La compression BC3 peut atténuer un motif fin à la frontière d’un bloc. L’alpha de la texture du simulateur reste indépendant du composite opaque utilisé pour le rendu. Le matériau rouge de la Zhonghua module la couleur du graphisme. Le repère vert y apparaît très sombre.

## Mesures et comparaison au laboratoire

| Essai de la fenêtre 007A sur RTX 5070 | Zhonghua | Formula K |
| --- | ---: | ---: |
| Images par seconde, rotation de 36 images | 166,2 | 164,5 |
| Moyenne GPU par image, 36 requêtes valides | 0,72 ms | 0,45 ms |
| Capture 2D jusqu’à l’acquittement contrôlé, hors regroupement | 148,1 ms | 476,5 ms |
| Dont décodage et actualisation côté vue | 8,2 ms | 24,1 ms |
| Projection orthographique CPU / OpenMP | 411,4 ms | 403,0 ms |
| Projection orthographique avec OpenCL | 369,5 ms | 379,2 ms |
| Dont durée du noyau OpenCL | 9,84 ms | 10,89 ms |
| Texels non transparents dans le cache | 43 103 | 55 926 |
| Différences CPU / OpenCL | 0 | 0 |

Mesures ponctuelles sur cette machine. La capture complète inclut la vérification des pixels dans la recette. Le temps de projection mesure l’appel de rendu du moteur, hors démarrage du processus, préparation du périphérique, encodage, IPC et rafraîchissement ODL. La commande **OpenCL** est facultative pour l’orthographique. La perspective suit le noyau CPU 003B. Le vérificateur a également exécuté les voies CPU et OpenCL séparément sur un second motif, puis la perspective CPU sur les deux profils. La lecture après transfert WebGL vérifie le contenu de la texture, indépendamment de la couleur du rendu PBR.

Le [laboratoire 006A](<file:///C:/Dev/OpenDarkLivery%20Studio%203D%20Lab/lot006a/RAPPORT.md>) relevait 431,8 ms par dépôt Zhonghua et 392,3 à 409,3 ms pour les projections Formula K. Le [rapport 006B2](<file:///C:/Dev/OpenDarkLivery%20Studio%203D%20Lab/candidate-006b2/RAPPORT.md>) donne 323,2 ms pour son dépôt Zhonghua et 83,1 images/s lors du redimensionnement. La rotation de caméra, le rendu du moteur et le dépôt de graphisme mesurent des actions différentes. Ces séries ne permettent pas de conclure à un gain global. Le transfert de l’atlas entier de 2 048² mérite d’être optimisé.

Les deux projets **Sources** du laboratoire ont été rejoués dans le moteur embarqué. Les pixels de leurs composites et les octets de leurs DDS reproduisent exactement les références 006B2. Les documents ODL utilisent un autre motif de contrôle. La recette automatisée dans la vraie fenêtre modifie le document natif, commande les cadrages, lance un rayon dans la scène et fait le parcours inverse, puis vérifie la projection, l’annulation, le rétablissement, la sauvegarde et le recalcul. Une seconde couleur permet de détecter la réutilisation erronée d’une image figée. L’annulation du recalcul puis celle du changement de couleur rétablissent les pixels attendus. La recette exerce les chemins de commande et de rendu, sans prétendre reproduire tous les gestes physiques de souris.

### Compatibilité 2D

- [Banc principal](file:///E:/OpenDarkLivery/Development/qualification/Integration007A/tests/integration-007A.trx) avec 568 réussites, zéro échec et zéro test déclaré ignoré. Les mêmes identifiants sont présents dans le [banc témoin](file:///E:/OpenDarkLivery/Development/qualification/Integration007A/tests/reference.trx), complété par la [reprise des deux transferts AC et PMR](file:///E:/OpenDarkLivery/Development/qualification/Integration007A/tests/reference-corrigee.trx) après fourniture des fichiers requis. Un conflit initial avec le test d’accueil a été corrigé en séparant les cartes 3D de la rangée avancée. Les tests soumis à des ressources optionnelles peuvent terminer sans scénario complet. Le décompte ne vaut pas validation de tous les jeux.
- [Neuf réussites complémentaires](file:///E:/OpenDarkLivery/Development/qualification/Integration007A/tests/controle-20261216-194724-complements.trx) sur la même DLL, comprenant la bibliothèque, le dépôt à plusieurs grossissements, la réutilisation d’un groupe éditable dans un autre V6, l’extraction de couleurs, l’export et la réutilisation des palettes.
- Trois projets natifs relus, réécrits en mémoire puis relus, avec contrôle d’identité, de nombre de calques et d’empreinte de guide. Oreca 07 AMS2 V6 à cinq calques, Corvette Z06 LMGT3 LMU V3 à cinq calques, Peugeot 306 Maxi ACR V6 à deux calques. L’ouverture effective de la Peugeot dans un autre onglet vérifie aussi l’absence du panneau 3D.

## Verdicts indépendants

| Axe | Verdict et portée |
| --- | --- |
| Technique | **GO pour la candidate locale 007A.** Les deux parcours, le calcul, les textures, le DDS et l’historique passent les contrôles décrits. L’ouverture de projets non inventoriés reste à étendre. |
| Géométrie | **GO limité aux couples et points vérifiés.** Les noyaux de raccord sont conservés. Une qualification exhaustive des coutures, des déformations, des symétries et des transitions entre panneaux reste ouverte pour chaque cible. |
| Matériaux | **Partiel.** Matériaux, environnement et textures du laboratoire repris. Cartes techniques séparées. Correspondance physique avec le rendu du jeu non établie. |
| Direction artistique | **Hors périmètre.** Les rectangles sont des mires techniques. Aucun projet de livrée artistique ni choix graphique nouveau. Pour une création, présenter deux compositions et consigner le choix avant réalisation. |
| Simulateur | **Non testé sur ces deux nouveaux DDS.** Aucun fichier du jeu modifié. Les essais antérieurs du laboratoire ne qualifient pas ces nouveaux exports. |

## Plan de transfert restant

1. **Cycle de vie du document.** Définir les relations de projection et l’édition des masques, la copie interdocuments, les groupes, clones et transformations de cache. Soumettre toute évolution du format natif à validation. Critère de sortie, reconstruire une projection après déplacement du projet entre deux profils propres, sans perte de source ni d’historique de travail.
2. **Interactivité.** Mesurer les mêmes gestes sous charge comparable dans les deux applications. Réutiliser les tuiles modifiées et la prévisualisation pendant le déplacement. Tester les onglets, les fenêtres flottantes, les facteurs DPI et les replis logiciels, puis comparer le backend OpenGL sur les mêmes couples.
3. **Véhicules et matériaux.** Étendre les contrôles de raccord, de déformation, de symétrie, de sélection et de protection. Qualifier chaque nouveau couple avant activation. Vérifier les cartes PBR séparément. Maintenir la Peugeot en 2D jusqu’à disponibilité d’un couple mesurable.
4. **Livraison produit.** Valider les deux DDS en simulateur dans un espace d’essai, vérifier les ressources distribuables, puis seulement décider d’une promotion. Le laboratoire reste indépendant.

## Reproduire et isoler

Les points d’entrée de production modifiés sont le projet OpenDarkLivery.Candidate.csproj et les fichiers MainWindow.WorkshopHome.cs, MainWindow.LiveryPreview.cs et MainWindow.ArtworkViews.cs dans Preparation/ODG-Reprise. L’import [MSBuild](Studio007A.targets) demande simultanément la configuration Integration007A et la propriété OdlIntegration007A=true. Le symbole ODL_INTEGRATION_007A limite les trois branchements à la candidate. L’activation de l’extension de bureau historique est neutralisée au démarrage de cette configuration. Préférences et recettes utilisateur restent dans le profil Utilisateur007A.

- Sources d’intégration dans `C:\Dev\OpenDarkLivery\Integration\Studio007A`. Assemblage et essais dans `E:\OpenDarkLivery\Development\qualification\Integration007A`. La Release canonique conserve l’empreinte SHA-256 `89a75c1299649cd1b3142553d505839467e3ef58f906df52b31f71b5be4ad9d9`. La DLL 007A vérifiée porte `dbcabe86eb0b7a74699f9ac8652715db4d2df12aeff5833fac3ba22f2e131c59`.
- Exécuter [Construire.ps1](Construire.ps1) depuis le répertoire d’intégration ODL pour recompiler sur ce poste avec le SDK .NET 10, le paquet WebView2 1.0.2903.40 vérifié dans le cache local, les dépendances verrouillées d’ODL et le laboratoire adjacent. Le paramètre `-SansRestauration` réutilise la restauration existante. Le banc de qualification conserve l’avertissement CS9113 existant du fichier Studio3dExtensionTests.cs.
- Les options `-Tests`, `-Complements`, `-Acquisition` et `-Recette` exécutent séparément les contrôles de la sortie construite. La recette ouvre la véritable fenêtre et en capture la zone cliente. Les nouvelles exécutions créent leur propre dossier horodaté. `-Verifier` contrôle les preuves figées de cette livraison avec [verifier.py](verifier.py). Les projets, les DDS, les recettes, les journaux et les images d’origine restent accessibles dans [preuves](file:///E:/OpenDarkLivery/Development/qualification/Integration007A/preuves/).
- Le lanceur du laboratoire indique toujours le lot 006A, version 0.6.1. Le socle réutilisé est bien 006B2, version 0.6.3. Aucun changement du raccourci Bureau, commit ou push.

[GLOBAL-AI-TIME-001 · JSON v1](interventions-v1.json) · [CSV v1](interventions-v1.csv). Intervention incomplète en l’absence de deux bornes attestées. Temps cumulé, temps sans chevauchement et coût fournisseur restent vides. Les mesures de rendu et de tests ne mesurent pas la durée de l’agent. Aucun collecteur activé.
