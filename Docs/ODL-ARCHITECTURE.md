# Architecture OpenDarkLivery

## Politique de capacité

Les dimensions et le nombre de ressources doivent être déterminés par le format, le simulateur, les capacités du moteur et les ressources disponibles. Les tailles de blocs et de tuiles servent à organiser le travail. La qualité d’aperçu peut être réglée ou adaptée avec un diagnostic visible. Les exportations utilisent la résolution demandée et une insuffisance de ressources interrompt l’opération avec ses dimensions et sa cause.

Le showroom utilise le moteur GPU lorsque le contexte graphique compatible est disponible. La voie logicielle conserve le rendu dans les environnements dépourvus de ce contexte.

## Candidate produit jusqu’au lot 018

La candidate `Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj` intègre
la chaîne de création de livrées dans la fenêtre principale et le
`CanvasViewportControl` existants. L’éditeur et le projet historique disposent
chacun de leur propre point d’entrée.

```mermaid
flowchart LR
    UI[Accueil et éditeur Avalonia] --> Doc[Document graphique et données de livrée]
    Doc --> ODL[Archive ODL versionnée]
    Doc --> Raster[Rendu du canvas existant]
    Raster --> Texture[Composition sur la grille du template UV]
    Texture --> Preview[Showroom GPU ou CPU et sélection liée]
    Model[Modèle autorisé ou reconstruction AutoMesh] --> Match[Association par véhicule et gabarit]
    Match --> Preview
    Preview --> Doc
    Texture --> Profile[Préflight et adaptateur de jeu]
    Profile --> Transfer[Export ou transfert local avec restauration]
```

- **Projet et template.** Le format V3 conserve le graphe V2 et y ajoute le jeu,
  la voiture, la classe, les dimensions, les références des calques techniques,
  les zones, les variantes, le modèle et les réglages de sortie. Les projets
  graphiques ordinaires utilisent V2 tant que leurs données le permettent.
  V4 conserve notamment les calques importés, les retouches de peinture et les
  rapports d’import. V5 incorpore notamment les modèles portables, les profils
  UV et les sessions multi-atlas. V6 ajoute les groupes de calques et la
  participation à l’export indépendante de la visibilité de travail. La
  lecture accepte les versions V1 à V6. L’écriture sélectionne la version
  requise par les données du projet. Un projet V1 doit être enregistré sous
  un autre chemin. Les données incorporées sont vérifiées par empreinte.
- **Coordonnées.** Le document garde ses unités en millimètres. La texture
  utilise le cadre de page et des pixels d’origine supérieure gauche. Les zones
  sont des rectangles en UV normalisés, avec association facultative au nom d’un
  groupe OBJ. La composante V de l’OBJ est convertie à l’import. L’atlas vient
  du modèle choisi pour la voiture. Les îlots sont calculés à partir des arêtes
  communes du maillage portant les mêmes indices UV.
- **Outils.** Les objets existent dans le document graphique. Le placement en
  pixels utilise ses transformations et son historique. La bibliothèque et la
  répétition réutilisent les commandes de la candidate. Les variantes résolvent
  les variables de texte au rendu et préservent le contenu du document maître.
  Le placement symétrique transpose le centre de la décoration entre deux
  zones dont l’utilisateur a vérifié la correspondance UV linéaire. Il conserve
  l’orientation des logos et du texte.
  Une zone protégée exige une couverture opaque dans le masque fourni. La
  composition applique le fond, les niveaux RVB facultatifs puis le calque
  protégé. Le guide et les matériaux sont exclus de la texture de peinture.
- **Atelier mixte 2D/3D.** Le Studio importe OBJ, GLB et glTF. Le modèle et
  l’atlas sélectionnés sont vérifiés par empreinte. La bibliothèque restaure
  les associations préparées et V5 peut emporter le modèle avec le projet.
  Le picking relie les îlots, objets et texels à la sélection 2D. Les opérations
  de peinture et de continuité restent éditables dans le document.
- **UV Match et bibliothèque.** La coïncidence de faces, les repères UV
  contrôlés et la projection surfacique alimentent une association liée à
  l’identité de la voiture, à l’empreinte du guide et aux dimensions d’atlas.
  Le transfert 018 conserve les UV sources et ajoute un canal avec une
  provenance par primitive pour les coordonnées coïncidentes, projetées ou
  interpolées aux coutures. Les faces non vérifiées gardent leurs matériaux
  d’origine. Model Finder conserve les pistes par véhicule et la provenance
  des actifs dans la bibliothèque locale. [UV Match](ODL-3D-UV-TRANSFER-018.md) · [Model Finder](ODL-MODEL-FINDER-MODELES-REELS.md)
- **AutoMesh.** La chaîne expérimentale conserve les observations, les caméras,
  les UV et la provenance des compléments. Les lots 012 et 014 ajustent les
  panneaux courbes et leurs bords, le 015 diagnostique les surfaces
  concurrentes et le 016 reconstruit les pare-brise par pièce. Le 017
  qualifie aussi la vitre gauche de la GT. Les observations et le
  remplacement de pièces sont contrôlés sur des vues indépendantes.
  COLMAP, Open3D et l’inférence ONNX restent facultatifs. TRELLIS et TripoSR
  appartiennent au laboratoire externe. [Panneaux](ODL-3D-FORM-014.md) · [Diagnostic](ODL-3D-MESH-015.md) · [Pare-brise](ODL-3D-SIMULATOR-PROVIDER-016.md) · [Laboratoire](ODL-3D-HYBRID-017.md)
- **Présentation et auxiliaires.** Le Studio Photo & Vidéo partage le rendu
  et la caméra du showroom. Le graphe PBR et les canaux peints sont évalués
  avant la composition et l’export 3D. ODL Connect échange des paquets locaux
  avec Blender lorsque l’extension est installée.
- **Transfert.** L’adaptateur fixe les codecs, le nom des fichiers et la destination.
  Le transfert prépare les sorties dans un dossier temporaire local. Après
  confirmation, il contrôle à nouveau l’empreinte des cibles. Les fichiers déplacés
  et un reçu permettent de restaurer l’état précédent, y compris une cible
  initialement absente.

### Organisation UX validée

- L’accueil présente les trois grandes cartes d’origine avec leurs descriptions,
  puis les cinq cartes avancées. La rangée avancée se redistribue en fenêtre
  étroite. Le bandeau, la navigation et le parcours guidé restent accessibles.
- Le panneau droit de l’atelier contient une zone Calques avec les onglets
  **Mes calques** et **Calques du véhicule**, et **Propriétés** en dessous,
  à la même largeur. Un séparateur horizontal règle la répartition des hauteurs.
  L’état des onglets filtre la présentation selon le rôle et la provenance.
- Les commandes de visibilité globale couvrent les deux onglets. La visibilité
  de travail, le verrouillage et la participation à l’export sont indépendants.
  Lors d’une première modification de visibilité, la contribution précédente
  est conservée pour les projets qui déduisaient l’export de la visibilité.
  Les actions globales préservent les ressources protégées et leur texture.
- L’organisation est commune aux thèmes **Clair**, **Sport Racing** et **Système**.
  La validation utilisateur du lot 013 fixe ces décisions. Toute modification
  requiert son accord explicite. [Charte UX](CHARTE-UX.md)

### Parcours par jeu

| Jeu | État ODL et provenance du template |
| --- | --- |
| Le Mans Ultimate | Import d’une peinture TGA et de sa carte de régions adjacente, puis export et transfert. Le réglage par défaut écrit les deux TGA non compressés. L’option showroom reprend le couple observé dans le dossier du jeu, soit peinture 32 bits RLE et régions 24 bits non compressées, origine en bas à gauche. Préparer séparément le calque de protection du template officiel. Le jeu gère le rechargement, les matériaux et l’envoi depuis le showroom. [Guide Studio 397](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate) |
| iRacing | Export TGA RLE pour pilote ou équipe, avec numéro personnalisé et canal alpha selon le template de 1024 ou 2048 pixels carrés. À l’export, ODL peut joindre `car_spec_<id>.tga` ou `car_spec_team_<id>.tga`. Il encode le métal en rouge, la rugosité en vert, le bleu en blanc et le masque de réflexion facultatif dans l’alpha. Le simulateur génère le fichier `.mip`. [Guide des peintures](https://support.iracing.com/support/solutions/articles/31000133480-how-do-i-custom-paint-my-iracing-cars-) · [Cartes de matériaux](https://support.iracing.com/support/solutions/articles/31000153524-paint-textures) |
| Automobilista 2 | Export `BODY` de la Mercedes-AMG GT3 Evo en DDS BC1 avec mipmaps, en 4096 × 6144. L’installation met à jour l’entrée BODY du slot choisi dans le XML existant. ODL garde les autres entrées et le fichier DDS précédemment lié, et crée une sauvegarde restaurable. [Documentation Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/) |
| Assetto Corsa EVO | Le parcours de livrée externe associe le gabarit à un véhicule du garage SavedCar. Il prépare puis installe ou met à jour le paquet local. La transaction a été testée en dossier isolé et la qualification dépend de l’identité de la voiture et du guide. [Version 0.8](https://support.505games.com/hc/en/assetto-corsa-evo/articles/assetto-corsa-evo-0-8-update-steam-46) · [Version 0.8.1](https://support.505games.com/support/solutions/articles/150000230407-assetto-corsa-evo-patch-notes-0-8-1) |
| Assetto Corsa Rally | Carrosserie DDS BC3 avec alpha à 4096 × 4096, paramètres de peinture et icône 48 × 48. Le transfert peut joindre des DDS vérifiés pour le bandeau, la rugosité, le métal et le vernis. Les DDS annexes sont fournis par l’utilisateur à l’export. Le guide installé figure dans `acr/Content/LiveryTemplates/README.pdf`. |

Les exemples et les tests de comparaison restent locaux. La paire TGA non
compressée de la Corvette Z06 LMGT3.R a été chargée et contrôlée dans le showroom
LMU, sans envoi au serveur. La miniature du slot de recette de la Mercedes-AMG
GT3 Evo a été vérifiée dans AMS2. Ces résultats portent sur les voitures et les
formats essayés.

#### Recettes représentatives en jeu

Préparer un motif asymétrique identifiable et relever séparément le résultat du
transfert, le chargement par le jeu et le rendu observé.

- **LMU**. Utiliser le PSD officiel d’une voiture disponible et préparer la peinture,
  la protection et les régions. Suivre la procédure LMU ci-dessous pour le
  transfert, la vérification en jeu et la restauration.
- **AMS2**. Utiliser l’atlas BODY de la Mercedes-AMG GT3 Evo. Le build Steam
  `25391793` affiche les IDs 51 à 56 avec `-showLiveryIDs`. Le sélecteur
  affiche ces IDs et leurs noms issus du XML actif. Un exemple commenté dans
  le XML de distribution ne prouve pas qu’un ID existe en jeu. Pour les builds
  non vérifiés, le DDS reste exportable. Jeu fermé, confirmer le remplacement
  temporaire du slot choisi dans le préflight ODL.
  **Importer la miniature AMS2** accepte une vue PNG ou JPEG déjà cadrée sur
  la voiture et la convertit en DDS BGRA 32 bits 2048 × 600 sans mipmaps.
  Un DDS au même format peut aussi être joint. L’export unitaire produit
  `preview.dds` et renseigne `PREVIEWIMAGE` dans son XML si un slot est sélectionné.
  **Installer la miniature seule** laisse le DDS BODY en place et associe la
  miniature au seul slot confirmé. En cas
  d’installation du BODY puis de la miniature, restaurer d’abord la
  sauvegarde de la miniature, puis celle du BODY.
  Relancer, sélectionner ce slot, vérifier l’orientation et la netteté de la texture
  puis contrôler un deuxième slot existant. Restaurer depuis le reçu ODL et vérifier
  le retour au rendu antérieur.
- **Rally**. Utiliser le guide Peugeot 306 Maxi officiel et produire un décor de
  carrosserie asymétrique. Le template porte le nom `Peugeot306IIMaxi`. ODL repère
  le dossier `Peugeot306IIMaxiKitCar` créé par le jeu et accepte le nom du template
  si ce dossier sert déjà de destination dans une autre version. Si un bandeau
  est joint, utiliser le guide Windows de cette voiture. Pour la 306 Maxi, ODL
  fournit un DDS de vitrage transparent si aucun bandeau n’est joint. Cette
  texture séparée a corrigé le motif apparu dans la première recette lorsque
  le fichier de vitrage était absent. Le contrôle en jeu a confirmé le
  pare-brise transparent en vue extérieure et la carrosserie correcte.
  Un DDS de bandeau fourni
  par l’utilisateur reste prioritaire. Le guide Windows montre les îlots du
  vitrage, mais ne documente ni une inversion des axes ni des fichiers distincts
  pour les faces intérieure et extérieure. Installer dans un nouveau dossier
  puis ouvrir la sélection de livrée.
  Vérifier l’icône et inspecter la transparence de la peinture, le bandeau et
  la réponse des matériaux dans un replay éclairé.
- **EVO**. Dans une version prenant en charge les livrées externes, relever sur
  une voiture de recette l’exemple de paquet reconnu par le sélecteur de livrées.
  Identifier les chemins, les conventions de noms, les canaux et l’association avec
  la voiture avant de comparer le PNG intermédiaire et le résultat natif.
- **iRacing**. Dans une session d’essai locale, choisir une voiture dont le template
  documente les canaux. Exporter la peinture et sa carte spéculaire, les placer dans
  le dossier `paint` dédié à la voiture et recharger la peinture. Vérifier
  la création du `.mip` et comparer une zone métallique et une zone mate au soleil.

#### Installer, réinstaller et restaurer une paire TGA dans LMU

1. Relever le nom et la catégorie de la voiture dans le Showroom et vérifier
   qu’ils correspondent au PSD officiel utilisé dans ODL. La Porsche 911 GT3 R
   LMGT3 (`911GT3R_2024`, `Template_GT3_Porsche911LMGT3R*.psd`) et la Porsche 911
   RSR-19 GTE (`Porsche_911RSR-19_2023`, `Template_GTE_PorscheRSR.psd`) utilisent
   des templates distincts. L’export ODL affiche le véhicule et le template
   associés. LMU applique les TGA partagés à la voiture sélectionnée dans le
   Showroom. Relever
   le chemin actif indiqué par LMU et confirmer les chemins complets de
   `customskin.tga` et `customskin_region.tga` dans `UserData/Liveries`.
2. Avant le premier transfert, fermer LMU normalement et vérifier que le jeu et
   ses processus auxiliaires sont arrêtés. Copier les deux fichiers actifs vers
   un nouveau dossier de sauvegarde hors du jeu. Consigner dans un manifeste les
   chemins actifs et les SHA-256 d’origine. Vérifier les deux copies en calculant
   leurs SHA-256. Garder cette sauvegarde pour toute réinstallation de la même
   recette et vérifier à nouveau ses empreintes avant chaque transfert.
3. Calculer les SHA-256 des deux exports ODL. Copier uniquement ces deux TGA
   vers les chemins actifs et comparer les empreintes des destinations à celles
   des exports. En cas de refus d’accès, relever le chemin, l’erreur, les
   attributs et les droits. Arrêter la copie et garder la sauvegarde intacte. Si
   une seule copie a réussi, garder LMU fermé jusqu’à la restauration vérifiée
   des deux originaux.
4. Ouvrir le Showroom sur la voiture identifiée. Vérifier les deux aperçus sous
   **Fichiers de livrée** et le rendu sur la carrosserie sous plusieurs angles.
   Pour un changement à chaud lorsque le jeu autorise la copie, utiliser
   **Reload** si le bouton est disponible. Sinon, vérifier le rechargement
   automatique en observant le changement sur la voiture. Capturer les mêmes
   angles pour chaque variante. Une carte de régions uniformément noire permet
   d’observer le matériau de base. La vérification des variations de matériaux
   exige une carte de régions distinctes. La recette reste locale.
5. À la fin de la recette ou après un échec, fermer LMU normalement si le jeu est
   ouvert. Vérifier à nouveau les SHA-256 des sauvegardes, restaurer uniquement
   les deux TGA et comparer leurs empreintes actives à celles du manifeste. Si
   une empreinte diffère ou si l’accès est refusé, consigner l’état des deux
   fichiers et garder LMU fermé. Relancer le jeu uniquement après avoir vérifié
   les deux empreintes d’origine.

Le rechargement automatique des deux TGA est documenté depuis la [version 1.1 de LMU](https://guide.lemansultimate.com/hc/en-gb/articles/13848723925263-V1-1-0-0-Change-notes).

### Continuité carrosserie et variantes

L’outil **Continuité carrosserie** prend la couleur d’une décoration vectorielle
unie et projette un tracé droit ou courbe depuis la vue 3D. Le premier point
verrouille la caméra le temps du tracé. En mode **Largeur sur la surface**, la
caméra sert à placer les points. Les triangles traversés sont développés le long
de leurs arêtes et la largeur est exprimée en pourcentage de la diagonale de
l’OBJ. ODL reporte les contours dans chaque îlot UV et présente le résultat dans
l’aperçu 3D avant validation. Chaque point peut être déplacé en sélectionnant son
rang puis en cliquant sur la carrosserie. Le mode **Largeur (% vue)** reste
disponible pour les anciens projets et les corrections visuelles.

Le modèle OBJ et le guide UV doivent correspondre au projet. La projection refuse
les atlas superposés et les développés qui se recouvrent. Une courbure ambiguë ou une
bande tronquée est signalée. Déplacer des points, réduire la largeur ou scinder le
parcours permet de reprendre ces raccords. Les contours UV éditables et, pour la
largeur sur surface, les ancrages barycentriques sont enregistrés dans le V3.
L’ancienne vue est conservée pour reprendre le tracé. **Annuler** et **Rétablir**
restaurent les contours et le parcours ensemble.

Les variantes héritent des calques communs et de leurs variables de texte. Un
calque personnel permet de placer un drapeau, un numéro ou un logo indépendant.
L’aperçu et l’export composent uniquement le calque personnel de la variante
choisie. Le remplacement d’un logo commun conserve les placements de ses
occurrences et actualise leurs clones liés. L’export groupé écrit une sortie
distincte par variante et liste les sorties terminées si l’export est interrompu.

### Choix du rendu 3D

Le showroom utilise `OpenGlControlBase` pour accéder au contexte graphique partagé
avec Avalonia. Le maillage réside dans des buffers de sommets et d’indices. Les
programmes GLSL assurent la projection, la rasterisation et l’éclairage. Les
textures résident sur le GPU et une retouche locale peut alimenter uniquement
sa région modifiée. Les photos utilisent le même rendu avec lecture par tuiles
quand la mémoire ou les dimensions de framebuffer l’exigent. Le moteur CPU
partage les mêmes données et conserve les vues de diagnostic UV ainsi que le
repli en cas de contexte absent, logiciel ou incompatible.
[API Avalonia](https://docs.avaloniaui.net/api/avalonia/opengl/controls/openglcontrolbase) ·
[Référence OpenGL ES 3](https://registry.khronos.org/OpenGL-Refpages/es3.0/html/indexflat.php)

Le code prend en charge OpenGL 3.3 et OpenGL ES 3.0 avec les dépendances Avalonia
et .NET existantes sous licence MIT. Cette approche évite d’ajouter une
bibliothèque de rendu et permet de partager les shaders entre les pilotes
compatibles. Une intégration Direct3D directe aurait exigé un second backend
pour Linux et macOS. Un backend Vulkan ou Metal demanderait une couche
d’intégration supplémentaire avec le compositeur. Sur macOS, l’accélération de
ce showroom dépend de la disponibilité de l’interopérabilité OpenGL d’Avalonia.
Un contexte de composition accéléré peut donc coexister avec un showroom CPU.
[Licence Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/main/licence.md) ·
[Licence .NET](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) ·
[Rendu Avalonia sur macOS](https://docs.avaloniaui.net/docs/platform-specific-guides/macos)

Le menu **Caméra** permet de comparer le moteur automatique et le moteur CPU à
qualité identique. **Aide → Informations graphiques 3D** présente le moteur,
le pilote, les dimensions et les mesures disponibles. Le temps GPU provient
d’une requête de durée OpenGL. La cadence est relevée sur les images réellement
produites. La mémoire vidéo libre s’affiche lorsque le pilote expose cette
mesure. L’ombre de contact est analytique. Les reflets utilisent
l’environnement et restent une approximation de l’éclairage de la scène.

### Compilation locale

Voir les [instructions de compilation](../README.md#compiler-et-lancer) et les
[prérequis NuGet](../Preparation/ODG-Reprise/DEPENDANCES.md).
