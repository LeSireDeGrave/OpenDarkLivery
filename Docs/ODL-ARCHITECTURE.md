# Architecture OpenDarkLivery

## Candidate produit ODL-PRODUIT-012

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
    Texture --> Preview[Aperçu OBJ et sélection liée]
    Texture --> Profile[Préflight et adaptateur de jeu]
    Profile --> Transfer[Export ou transfert local avec restauration]
```

- **Projet et template.** Le format V3 conserve le graphe V2 et y ajoute le jeu,
  la voiture, la classe, les dimensions, les références des calques techniques,
  les zones, les variantes, le modèle et les réglages de sortie. Les projets
  graphiques ordinaires s’écrivent toujours en V2. Un projet V1 doit être enregistré
  sous un autre chemin. Les PNG techniques sont incorporés et associés à leurs
  empreintes. Le V3 admet jusqu’à 256 Mio de ressources binaires décompressées,
  sous réserve du budget mémoire du processus.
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
- **Aperçu 3D.** Le rendu CPU utilise `System.Numerics`, un tampon de profondeur,
  l’interpolation UV en perspective et une `WriteableBitmap` Avalonia. Le rendu
  du maillage est borné et exécuté hors du thread de l’éditeur. Aucun modèle
  propriétaire n’est fourni. L’import attend un OBJ triangulé Y vertical, avec
  UV dans l’atlas [0, 1]. La paire modèle/template est confirmée par l’utilisateur
  et contrôlée par empreintes. Le modèle doit être resélectionné après réouverture.
  La sélection 2D teinte l’emprise UV dans l’aperçu confirmé. Le clic 3D repère
  une surface et la zone ou la décoration correspondante dans l’éditeur.
- **Transfert.** L’adaptateur fixe les codecs, le nom des fichiers et la destination.
  Le transfert prépare les sorties dans un dossier temporaire local. Après
  confirmation, il contrôle à nouveau l’empreinte des cibles. Les fichiers déplacés
  et un reçu permettent de restaurer l’état précédent, y compris une cible
  initialement absente.

### Parcours par jeu

| Jeu | État ODL et provenance du template |
| --- | --- |
| Le Mans Ultimate | Import d’une peinture TGA et de sa carte de régions adjacente, puis export et transfert. Le réglage par défaut écrit les deux TGA non compressés. L’option showroom reprend le couple observé dans le dossier du jeu, soit peinture 32 bits RLE et régions 24 bits non compressées, origine en bas à gauche. Préparer séparément le calque de protection du template officiel. Le jeu gère le rechargement, les matériaux et l’envoi depuis le showroom. [Guide Studio 397](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate) |
| iRacing | Peinture personnelle RGB 24 bits, TGA RLE, nom `car_<id>.tga`, dépôt dans le dossier de la voiture. Les templates sont dans le gestionnaire des voitures. Les profils à alpha et les cartes spéculaires restent à intégrer. [Guide iRacing](https://support.iracing.com/support/solutions/articles/31000133480-how-do-i-custom-paint-my-iracing-cars-) |
| Automobilista 2 | Export `BODY` de la Mercedes-AMG GT3 Evo en DDS BC1 avec mipmaps, en 4096 × 6144 d’après le template et les fichiers de carrosserie de l’installation locale. Le guide PNG réduit conserve le rapport 2:3. Le fichier `body.dds` s’associe manuellement à l’entrée `BODY` du XML d’override. [Documentation Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/) |
| Assetto Corsa EVO | Édition avec template importé. L’import externe est disponible dans le jeu depuis la 0.8. L’adaptateur ODL reste à qualifier contre les templates et le guide du SDK. [Annonce Kunos](https://assettocorsa.gg/assetto-corsa-evo-early-access-08-now-available/) |
| Assetto Corsa Rally | Export carrosserie DDS BC3 avec alpha, 4096 × 4096 et sans mipmaps, `livery.json` et icône 48 × 48. L’installation ajoute un dossier dans celui de la voiture pendant que le jeu est fermé. Les calques de vitrage, rugosité, métal et vernis restent à intégrer. Le guide du jeu est dans `acr/Content/LiveryTemplates/README.pdf`. [Notes Supernova sur Steam](https://steamcommunity.com/app/3917090/announcements/) |

Les exemples et les tests de comparaison restent locaux. Les exports ont été
vérifiés sur les textures et leurs en-têtes. Le rechargement dans les jeux reste
à qualifier sur la candidate.

### Choix du rendu 3D

- Le rendu CPU s’intègre à Avalonia (MIT) et au runtime .NET (MIT), avec les dépendances
  déjà présentes. C’est la solution choisie pour le parcours actuel. Les maillages
  denses, les performances et les systèmes autres que Windows restent à qualifier.
  [Licence Avalonia](https://github.com/AvaloniaUI/Avalonia/blob/main/licence.md) ·
  [Licence .NET](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT)
- `OpenGlControlBase` (MIT via Avalonia) permet une accélération GPU avec intégration
  au cycle de vie du contrôle. Une évolution GPU exige de qualifier les profils
  OpenGL et les pilotes sur chaque système. [API Avalonia](https://docs.avaloniaui.net/api/avalonia/opengl/controls/openglcontrolbase)
- OpenTK (MIT) fournit les liaisons OpenGL. HelixToolkit.Avalonia.SharpDX (MIT) fournit
  une scène via DirectX 11. Ces options ajoutent une dépendance structurante. Le backend
  DirectX 11 requiert une solution distincte pour Linux et macOS.
  [Licence OpenTK](https://github.com/opentk/opentk/blob/master/LICENSE.md) ·
  [Documentation HelixToolkit](https://github.com/helix-toolkit/helix-toolkit/blob/develop3/Source/Documentation/index.md/)

### Compilation locale

Voir les [instructions de compilation](../README.md#compiler-et-lancer) et les
[prérequis NuGet](../Preparation/ODG-Reprise/DEPENDANCES.md).
