# Charte UX OpenDarkLivery

L’utilisateur a validé l’organisation du lot 013 après la recette native
Windows à 3440 × 1440. Cette charte fixe l’accueil et le panneau droit de
l’atelier. Leur organisation, leurs proportions validées, leurs libellés,
leurs descriptions et leurs icônes requièrent un accord explicite de
l’utilisateur avant modification.

## Ateliers par onglets

Dans l’éditeur, les onglets occupent la largeur du canevas, sous les commandes communes et juste au-dessus des règles. Chaque document présente une miniature de son contenu et un nom court. La couleur d’accent identifie l’onglet actif. Un point signale les modifications à enregistrer. L’infobulle donne le titre complet, le simulateur du projet et le chemin du fichier enregistré. Le bouton **+** ouvre un atelier et chaque bouton **×** ferme son document.

Les lots ODL-UX-CANEVA-COMPACT-001 et ODL-UX-MULTIDOCUMENT-003 réunissent les onglets et les quatre commandes d’orientation du gabarit sur une ligne. Ces commandes restent à droite avec leurs icônes, infobulles et cibles de 36 × 36 unités logiques. Si le canevas devient trop étroit, la rangée s’étend sur toute la largeur de l’atelier.

**Accueil** reste épinglé à gauche, sans bouton de fermeture. Un clic affiche l’accueil en conservant les ateliers ouverts, leurs calques, leurs modifications et leur état de travail. Seuls les onglets de documents défilent. La molette et les flèches permettent de parcourir la rangée en cas de débordement. L’activation d’un document révèle son onglet. Le menu de recherche liste tous les ateliers ouverts et les filtre par nom.

Le bouton **+** reste accessible à côté de la liste des ateliers. Il propose **Nouvel atelier** et **Ouvrir une livrée**. Le nouveau document demande le simulateur et le véhicule, puis le gabarit si nécessaire. L’ouverture d’une livrée lance directement le sélecteur de fichiers.

**Ctrl+Tab** et **Ctrl+Maj+Tab** passent à l’atelier suivant ou précédent. **Ctrl+Maj+Page précédente** et **Ctrl+Maj+Page suivante** déplacent l’onglet actif. Ces commandes figurent aussi dans le menu **Ateliers**. **Ctrl+T** ouvre un atelier et **Ctrl+W** ferme l’atelier actif.

Un changement d’onglet conserve le cadrage, la sélection et l’historique. Pour enregistrer une deuxième version d’un projet déjà ouvert dans un autre onglet, utiliser **Enregistrer sous** et choisir un nom distinct. À la fermeture d’un projet modifié, les choix sont **Enregistrer**, **Ne pas enregistrer** et **Annuler**.

Le lot ODL-UX-ATELIER-CLOSE-001 applique la même protection à la croix d’onglet, à **Ctrl+W**, au menu de fermeture du projet et à la barre d’état. Une annulation ou un échec d’enregistrement laisse le document ouvert. La fermeture du dernier atelier affiche l’accueil sans créer de projet à enregistrer. L’arrêt de l’application exige une action explicite.

## Guides et symétrie dans l’atelier UV

- Le clic droit sur un guide permet de le renommer, de le verrouiller ou le déverrouiller, de le supprimer et de le désigner comme axe. **Revenir au mode alignement** retire ce rôle. Le guide choisi porte un trait d’accent tiret-point et le libellé **Axe de symétrie** suivi de son nom. Les autres guides servent à l’alignement.
- Sélectionner les objets puis ouvrir **Duplication symétrique…** depuis l’axe. Choisir le côté source. Le centre de chaque objet admissible est reporté à la même distance de l’autre côté du guide. **Conserver l’orientation**, **Retourner en miroir** et **Tourner de 180°** règlent le contenu séparément. Le canevas affiche l’aperçu jusqu’à l’application ou l’annulation.
- La duplication ponctuelle crée des copies indépendantes. La **Symétrie active** crée des copies liées qui suivent le contenu et le placement de la source autour de l’axe choisi lors de la création. Utiliser les poignées ou **Propriétés** pour décaler, faire pivoter ou redimensionner la copie liée. Ses corrections restent en place après une modification de la source et à la réouverture.
- Dans **Calques**, l’icône de chaîne et son infobulle identifient le clone et indiquent sa source. **Réinitialiser la symétrie** efface les corrections de la copie et conserve le lien. **Rompre le lien** fige le résultat en objet indépendant.
- En peinture UV, la symétrie active reflète les pixels du côté source pour le pinceau, l’aérographe, la gomme, le doigt, le pot et le dégradé. Les limites de la sélection et les masques de peinture s’appliquent aux deux côtés. Le geste se lance du côté source.
- Les noms, positions, verrous, réglages et axe appartiennent au projet de l’atelier. Les commandes de guide et l’application des copies passent par l’historique de cet atelier. Les réglages suivent le projet enregistré en ODL V6.

## Accueil

- Trois grandes cartes d’origine avec leurs descriptions complètes, leurs
  icônes, leur hauteur et leurs espacements. **Créer pour une voiture**,
  **Créer un design libre** et **Ouvrir un projet .odl**.
- Cinq cartes avancées de dimensions identiques lorsque le Studio 3D est activé, avec icône, titre,
  description et surface cliquable. **Importer un modèle 3D**, **AutoMesh**,
  **Model Finder**, **ODL Connect** et **Importer un gabarit**. En fenêtre
  étroite, les cartes avancées se redistribuent sans débordement horizontal.
- Au premier lancement, le Studio 3D est désactivé et **Importer un gabarit**
  est la commande avancée affichée. Le menu **Extensions** permet de choisir
  le Studio 3D depuis l'accueil ou l'atelier. En UV seul, le canevas occupe la
  zone de travail disponible.
- Le bandeau OpenDarkLivery, le logo, la navigation latérale, le parcours
  guidé, les projets récents et la bibliothèque des jeux restent accessibles.
  La barre de menus horizontale est masquée uniquement à l’accueil.

## Calques et propriétés

- Le panneau droit est vertical à toute largeur. **Propriétés** est sous
  **Calques**, dans la même colonne. Le séparateur horizontal répartit leur
  hauteur. La largeur et la répartition sont mémorisées.
- **Mes calques** et **Calques du véhicule** sont deux onglets de la même
  zone. Le premier regroupe la création et la décoration personnelles,
  dont la peinture de base éditable. Le second présente les références et
  ressources techniques selon leur rôle et leur provenance. Le changement
  d’onglet conserve les données sources et l’ordre de composition.
- Les rangées restent lisibles sur une ligne par calque. Elles affichent
  l’œil, le type, le nom et le cadenas. La sélection utilise un fond
  discret. Les commandes communes restent sous la liste et les opérations
  complémentaires dans le menu contextuel. Les propriétés dépendent de
  la sélection.

## Couleurs dans l’atelier

- Décision du propriétaire **ODL-UX-PALETTE-001**. Le bandeau horizontal
  inférieur, ses pastilles numérotées et son défilement sont retirés. Le
  canevas UV occupe la hauteur libérée, jusqu’à la barre d’état.
- Les couleurs de fond et de contour, la pipette, les couleurs personnalisées
  et les favoris restent accessibles dans les propriétés contextuelles et les
  sélecteurs existants. Le pinceau, l’aérographe et le pot de peinture ont
  chacun accès au sélecteur contextuel. Les formes et les textes utilisent
  leurs propriétés. Aucune palette permanente de remplacement.
- La disposition est la même en **Clair**, en **Système** lorsque Windows
  utilise le mode sombre et en **Sport Racing**.

## Opacité dans l’atelier

- **ODL-UX-OPACITE-001.** Les opacités de création utilisent une glissière
  horizontale de 0 à 100 % et un champ modifiable. L’aperçu évolue pendant le
  geste. Un changement validé compte pour une seule opération Annuler/Rétablir.
  L’opacité du guide UV et les canaux alpha techniques gardent leurs propres
  réglages.

## Installation des livrées

- Présenter le parcours guidé par défaut avec une action principale par
  étape. Les entrées **Installer ma livrée** et **J’ai une livrée** partagent
  les étapes **Choisir**, **Installer** et **Visualiser** pour AMS2, Rally,
  EVO et LMU. Garder **Mode manuel** accessible à chaque étape et conserver
  le véhicule et les choix encore valides lors du changement de mode.
- Pour AMS2, afficher la variante et le build avec les cartes. Juxtaposer
  le libellé original agrandi et le champ modifiable. Signaler les doublons
  et les lectures incertaines avant la validation groupée. Conserver le
  cadrage manuel et la saisie directe.
- Distinguer le choix de la cible de la confirmation d’écriture. Afficher
  la destination et les remplacements prévus, puis proposer la restauration
  des sauvegardes compatibles.

## Visibilité de travail et export

- Au-dessus des onglets, des commandes lisibles permettent de tout afficher,
  tout masquer, inverser, isoler la sélection et restaurer l’état précédent.
  Leur périmètre global couvre les deux onglets. Les actions limitées à un
  onglet ou à un groupe indiquent leur périmètre.
- La visibilité de travail reste distincte du verrouillage et de la
  participation à l’export. Un calque verrouillé peut être masqué. L’œil d’un
  groupe distingue les états visible, masqué et mixte. Les commandes globales
  préservent la texture destinée au simulateur.
- L’organisation est commune aux trois thèmes officiels **Clair**,
  **Sport Racing** et **Système**.
