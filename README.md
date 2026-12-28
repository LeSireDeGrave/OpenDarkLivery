# OpenDarkLivery

**OpenDarkLivery V1.0.2 — Version stable** · Windows 11 x64 · Recette utilisateur définitivement validée. [Télécharger](https://github.com/LeSireDeGrave/OpenDarkLivery/releases/tag/v1.0.2) · [Notes FR / EN](Docs/RELEASE-v1.0.2.md). Retrouvez CM-ACR dans **À propos → Découvrez également**.

### Version de secours

**OpenDarkLivery V1.0.1** · Windows x64. Version interne validée `1.0.1-rc.3`. [Télécharger / Download](https://github.com/LeSireDeGrave/OpenDarkLivery/releases/tag/v1.0.1) · [Installation FR / EN](Docs/RELEASE-v1.0.1.md) · [Historique V1.0.0](Docs/RELEASE-v1.0.0.md).

OpenDarkLivery est un éditeur de livrées de course sous .NET 10 et Avalonia. La
[candidate produit](Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj) utilise
le canvas et les outils vectoriels issus d’OpenDarkGrave.

Le checkpoint de départ est `549517ee23e3b6cf5ce619f6fd9f3e8d31b10484`.
Les corrections de perspective, zoom, performance et validation des réglages sont conservées. La validation locale ne vaut pas qualification de tous les véhicules en jeu.

- Atelier 2D et Studio 3D dans une fenêtre principale, disposition mémorisée et mesure du délai de chargement.
- Bibliothèques UV et modèles personnels GLB/glTF. Un modèle importé peut servir aux essais avant association à un véhicule et à un atlas. Sa présence dans la bibliothèque ne garantit aucune compatibilité en jeu.
- Lecture, édition et export DDS selon le format, matériaux et finitions, nommage, installation et restauration selon le profil.
- Palettes, pipette, harmonies, extraction de couleurs, couleurs liées et remplacement global.
- Répétitions paramétriques et 23 motifs éditables, dont les chevrons, le damier et les points. [Fonctions et limites de local009](Docs/ODL-PARAMETRIC-PATTERNS-001.md)
- Le lecteur accepte les schémas de projet `.odl` V1 à V12, avec les limites propres aux archives historiques. À l’enregistrement, le contenu détermine le schéma nécessaire. Un calque avec remplissage nécessite V11. Certaines finitions par zone, compositions de variante, propriétés graphiques, densités de masque ou liaisons de découpe nécessitent V12. Un ancien lecteur dont le maximum est inférieur au schéma écrit ne peut pas rouvrir cette sauvegarde. [Formats et contrôles historiques](Docs/REGISTRE-FONCTIONNEL.md)
- Accueil à trois grandes cartes. Dans l’atelier, **Mes calques** et **Calques du véhicule** partagent le panneau **Calques**, au-dessus de **Propriétés**. [Charte UX](Docs/CHARTE-UX.md)
- [Import multicouche PSD et XCF](Docs/ODL-PSD-XCF-IMPORT-007.md) comme document libre ou template UV.
- Préflight, export et transfert local pour LMU, AMS2, Assetto Corsa EVO,
  Assetto Corsa Rally, Assetto Corsa (2014) et Project Motor Racing selon le profil et le véhicule.
  [Registre des fonctionnalités](Docs/REGISTRE-FONCTIONNEL.md)

iRacing, RaceRoom et RENNSPORT sont suspendus. LibreCorsa est retiré de la sélection. [Conditions de reprise](Docs/FEUILLE-DE-ROUTE.md)

## Créer et installer une livrée 2D

Choisissez le jeu, la catégorie et la variante du véhicule, puis associez
son gabarit. Pour importer une texture complète, choisissez l’ajustement au
cadre UV. ODL conserve les proportions et signale les textures connues qui
utilisent un autre atlas. Une texture seule reste exportable lorsque le profil
ne dispose pas des ressources nécessaires à l’installation.

Dans **Installer la livrée** pour Automobilista 2, suivez le guide ou choisissez
**Je le fais manuellement**. Avec `-showLiveryIDs`, ouvrez les livrées de la
voiture dans le jeu. Importez ou collez une capture dans ODL. Comparez les
identifiants agrandis aux champs des cartes, corrigez les erreurs et vérifiez
individuellement les lectures incertaines. Confirmez le lot avant de choisir
une vignette. Les miniatures restent dans le profil local, associées à la
variante et au build. Les références du serveur restent indicatives.

La sélection seule ne modifie aucun fichier du jeu. Avant le remplacement,
vérifiez la destination proposée et confirmez l’installation. **Restaurer une
version** propose les sauvegardes compatibles avec les fichiers en place.

## Manuel utilisateur de la référence V1

Ce guide décrit les commandes présentes dans la référence locale. Le centre d'aide hors connexion et son glossaire se trouvent dans **Aide**. Le document Word `ODL_Workflow_Utilisateur_V1.docx` est un cahier des charges historique de novembre 2026 ; ses propositions et sa liste ancienne de jeux ne sont pas un inventaire de fonctions livrées.

### Installation et premiers pas

Sous Windows x64, le binaire actuel requiert le runtime .NET 10 ; le Studio 3D utilise WebView2. Ouvrez le raccourci officiel OpenDarkLivery. Le profil, les bibliothèques et les projets doivent rester séparés des fichiers du programme. Une mise à jour conserve une version validée de secours ; ne supprimez pas la référence avant votre validation. Le parc personnel et les ressources des jeux ne font pas partie d'un paquet public par défaut.

### Assistant de première ouverture · V1.0.2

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

### Importer un modèle et ouvrir le showroom

Importez un modèle personnel par la bibliothèque, puis sélectionnez le matériau et les UV exploitables. Le showroom aide à examiner les volumes ; un modèle non calibré ou sans correspondance démontrée ne permet pas de certifier la position en jeu. L'export générique reste distinct de l'installation native. L'édition directe de la décoration et de la peinture sur la carrosserie 3D est une évolution future, hors prérequis V1.

### Enregistrer et récupérer

Enregistrez en `.odl` pour conserver les objets, calques, effets et ressources éditables. Utilisez **Enregistrer sous** pour travailler sur une copie d'un ancien projet ; un ancien lecteur peut refuser un schéma plus récent. Les instantanés du projet complètent cette sauvegarde. Après une interruption, consultez le dernier fichier enregistré et les sauvegardes disponibles. Un export texture seul ne reconstitue pas le projet. L'historique Annuler/Rétablir de la session n'est pas une sauvegarde indépendante.

### Exporter puis installer la livrée

Consultez **Texture finale**, effectuez le préflight et choisissez le profil réel du véhicule. Les guides UV ne sont pas la peinture à livrer. LMU produit `customskin.tga` et `customskin_region.tga`. AMS2 respecte les dimensions du BODY, son format natif et la couverture confirmée ; le parcours BC3/DXT5 conserve l'alpha et les zones protégées. Ne forcez pas une conversion BC3 vers BC1. Les en-têtes DDS DX10 restent refusés par le lecteur DXT5 actuel.

Dans **Installer**, vérifiez destination, véhicule, identifiants, slot et sauvegardes avant de confirmer. L'assistant utilise les conventions du profil ; **Restaurer une version** propose les sauvegardes compatibles. Ne remplacez pas manuellement des fichiers du jeu pour contourner un refus. Le succès de la transaction ou du showroom ne remplace pas l'observation de la bonne livrée sur la bonne voiture dans le jeu.

### Compatibilités et ressources manquantes

Les six parcours actifs sont LMU, AMS2, AC 2014, EVO, Rally et PMR. Les preuves et restrictions exactes figurent dans le [bilan V1](Docs/ODL-V1-FINALISATION-001.md). Les gabarits AMS2 manquants se complètent progressivement ; les slots doivent être confirmés dans le build du jeu. EVO dispose localement de 73 PSD officiels et de 67 associations démontrées : 240Z Tuned, AE86 Tuned, Supra V2 Drift, Ferrari F2004, Ferrari SF-25 et Mercedes-AMG GT2 restent non associés. Les modèles et gabarits personnels ne sont pas distribués avec le logiciel.

### Dépannage courant

- Recherche vide : effacez la saisie puis réinitialisez les filtres. Actualiser conserve leur rôle de filtrage.
- Objet sans effet visible : contrôlez calque actif, visibilité, opacité, verrouillage, masque et sélection ; ne supprimez pas une protection technique.
- Export refusé : lisez le préflight, contrôlez identité du véhicule, guide, dimensions, matériau et couverture. Associez une ressource vérifiée au lieu de renommer arbitrairement un fichier.
- Studio indisponible : vérifiez WebView2, le modèle et ses ressources externes ; utilisez le document 2D et l'export générique lorsque le parcours le permet.
- Police ou image différente après réouverture : vérifiez les ressources du document et la police du poste, puis rouvrez une copie enregistrée.
- Livrée absente en jeu : vérifiez le véhicule exact, la destination, le slot ou le mod activé et les instructions de l'assistant. Conservez les sauvegardes jusqu'à confirmation.

## Historique de la reconstruction 3D

Les essais AutoMesh ont porté sur plusieurs méthodes, de l’enveloppe multivue
aux panneaux UV sous contraintes et aux vitrages reconstruits par pièce.
TRELLIS a été testé en laboratoire pour la géométrie. Sa couverture UV reste
insuffisante pour une livrée complète. Les associations 3D sont qualifiées
par véhicule et par gabarit. [AutoMesh et TRELLIS](Docs/ODL-3D-HYBRID-017.md) · [Modèles automobiles recherchés](Docs/ODL-MODEL-FINDER-MODELES-REELS.md)

L’utilisateur a confirmé l’affichage en jeu de la livrée **Peugeot 306 II Maxi
Kit Car** dans Assetto Corsa Rally. Cette recette couvre la livrée exportée et
installée à partir du guide officiel. La géométrie 3D de la Peugeot reste à
qualifier. [Recettes des lots 010 et 011](Docs/ODL-3D-FORM-011.md)

Le transfert UV surfacique a été qualifié sur une géométrie retriangulée, une
retopologie proche et une légère déformation. Sur cette dernière, la recette
initiale mesure **97,74 à 98,39 %** de surface peignable exploitable. Les
maillages TRELLIS ne couvrent que **24,95 %** au mieux à la clôture.
Les autorisations d’utiliser des géométries natives des simulateurs sont en
attente. [Recette UV 018](Docs/ODL-3D-UV-TRANSFER-018.md) · [Consolidation et audit](Docs/ODL-GIT-CONSOLIDATION-004.md)

Le [registre fonctionnel](Docs/REGISTRE-FONCTIONNEL.md) précise les parcours
opérationnels, les essais et les validations restantes.
L’ergonomie du lot 013 a été validée par l’utilisateur et s’applique aux
thèmes **Système**, **Clair** Rallye et **Sport** Racing.

## Compiler et lancer

Fournir le SDK WebView2 et le runtime Studio via `StudioSdk` et `OdlStudioRuntime`
selon les [cibles Studio](Preparation/ODG-Reprise/StudioProduct/StudioProduct.targets).
Passer `-p:Version=<version-explicitement-autorisée>` à la compilation pour reproduire le numéro
de recette. Les ressources privées et les preuves locales sous `artifacts/`
citées dans les comptes rendus ne sont pas distribuées avec les sources.

Installer le SDK .NET 10 et préparer le [flux local VectorCore](Preparation/ODG-Reprise/DEPENDANCES.md).
Avalonia.Skia 12.2.2 provient de NuGet.org. Sous Windows, les sorties de
développement ODL vont par défaut sur `E:\OpenDarkLivery\Development`. Pour un
autre volume, définir la variable `OdlArtifactsRoot` dans le terminal sur un
chemin absolu. Utiliser le script
depuis la racine du dépôt pour placer aussi les fichiers temporaires et les
caches NuGet du processus dans le même dossier.

```powershell
powershell -NoProfile -File Scripts/Invoke-OdlDev.ps1 restore OpenDarkLivery.slnx --locked-mode
powershell -NoProfile -File Scripts/Invoke-OdlDev.ps1 build OpenDarkLivery.slnx -c Release --no-restore '-p:UsedAvaloniaProducts='
powershell -NoProfile -File Scripts/Invoke-OdlDev.ps1 run --project Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj -c Release --no-build --no-restore
```

### Stockage de développement

Vérifier l’espace libre sur C: et E: avant une qualification importante. Les
sorties réutilisent les sous-dossiers `bin`, `obj` et `packages`. Placer les
fixtures, projets d’essai, captures, rapports et textures temporaires dans
`qualification` ou `tmp` sur E:. Réutiliser les fixtures disponibles et retirer
les résultats régénérables devenus inutiles. Si E: est indisponible, arrêter la
compilation ou la qualification jusqu’à son retour.

Les sources, ressources du logiciel et données Git restent dans le dépôt. La
restauration NuGet réutilise le cache historique ODL lorsqu’il est disponible.
Les nouveaux paquets vont dans le cache E: commun aux projets ODL.

[Historique](CHANGELOG.md) · [Feuille de route](Docs/FEUILLE-DE-ROUTE.md) ·
[Architecture et prise en charge des jeux](Docs/ODL-ARCHITECTURE.md) ·
[Contrat ODL V2](Preparation/ODG-Reprise/ODL-V2-CONTRAT.md) ·
[Licences et notices](Docs/THIRD_PARTY_NOTICES.md)

OpenDarkLivery est distribué sous GPL-3.0-or-later. [Licence](LICENSE)

## GLOBAL-AVALONIA-UPGRADE-002

La mise à jour initiale omettait le parc et une partie du moteur Studio. Pour les prochaines mises à jour, suivre la [procédure de déploiement](Docs/ODL-AVALONIA-12.2.2-FINALISATION-002.md) et les [prérequis de restauration verrouillée](Preparation/ODG-Reprise/DEPENDANCES.md).

20 décembre 2026 — GLOBAL-AVALONIA-UPGRADE-002 (PC Gaming). Avalonia 12.2.2, compilation Release et lancement Windows depuis le raccourci canonique réussis. Installation précédente conservée pour retour arrière. Qualification rapide Windows uniquement. Skia local 12.2.2.1-odg.1. Six tests StartupLayoutTests réussis. Bootstrap Release compilé.
