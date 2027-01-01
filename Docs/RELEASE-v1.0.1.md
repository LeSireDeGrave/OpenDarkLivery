# OpenDarkLivery V1.0.1 — Windows x64

Le Sire de Grave - Software Studio · Assistance au développement avec ChatGPT / Development assistance by ChatGPT.

## Français

Cette version de maintenance distribue le binaire Windows validé par le propriétaire. L’application conserve son numéro interne `1.0.1-rc.3`.

- **Données.** La suppression définitive des modèles personnels vérifie leur emplacement physique et prépare une récupération. Le renommage conserve les associations récentes. Une sauvegarde de bibliothèque est vérifiée avant de remplacer la précédente. L’incorporation des ressources 3D vérifie leur emplacement à la lecture et à l’écriture.
- **Modèles et UV.** Le filtre Partiel retrouve les associations concernées. Le réimport tient compte des fichiers compagnons modifiés. Le classement manuel des surfaces aérodynamiques préserve leur édition et la protection des matériaux techniques. Le diagnostic d’orientation des bandes de triangles glTF conserve les identifiants de faces.
- **Images et exports.** Le décodage et le redimensionnement tiennent compte de la mémoire disponible. L’écriture disque des exports libère le fil d’interface. La bibliothèque UV distingue mieux les chemins dont la casse diffère. ODL utilise Avalonia.Skia officiel 12.2.2. Le manuel précise la lecture des schémas ODL V1 à V12.

**Installation et mise à jour.** Windows 10/11 x64, runtime .NET 10 x64 et Microsoft Edge WebView2 requis. Télécharger l’EXE et vérifier son empreinte dans SHA256SUMS.txt. L’installateur est sans signature numérique. Il installe pour l’utilisateur courant, conserve le profil séparé et crée les raccourcis Bureau et menu Démarrer. Pour revenir en arrière, désinstaller la V1.0.1 depuis les applications installées de Windows. La désinstallation sélective protège les fichiers personnels ou modifiés et restaure les anciens raccourcis sauvegardés.

**Périmètre.** L’atelier de projection intégré est disponible. La session d’extension Studio 3D reste désactivée au lancement. Son découplage est en préparation. Fournir ses propres ressources de véhicule et de jeu. La compatibilité des modèles personnels dépend de leurs matériaux et de leur correspondance avec le gabarit UV. La qualification des volumes sensibles à la casse reste partielle. Linux et macOS restent à qualifier. Aucune nouvelle campagne générale en jeu.

## English

This maintenance release ships the Windows binary accepted by the owner. Its internal version remains `1.0.1-rc.3`.

- **Data protection.** Permanent model deletion verifies physical ownership and prepares recovery. Renaming preserves recent associations. Library backups are checked before replacement. Embedded 3D assets are checked against the model’s physical directory during reading and packaging.
- **Models and UVs.** The Partial filter works again. Reimport detects changed companion files. Manually classified aerodynamic surfaces remain editable and technical materials stay protected. glTF strip orientation checks preserve face identifiers.
- **Images and exports.** Image decoding and resizing account for memory requirements. Disk writes during image export run off the UI thread. UV path comparisons account for case differences. ODL uses official Avalonia.Skia 12.2.2. The guide documents ODL schemas V1 through V12.

**Install or update.** Requires Windows 10/11 x64, .NET 10 x64 runtime and Microsoft Edge WebView2. Check the downloaded EXE against SHA256SUMS.txt. The installer is unsigned. It installs per user, keeps the profile separate and creates Desktop and Start menu shortcuts. To roll back, uninstall V1.0.1 from Windows Installed Apps. Selective removal preserves personal and modified files and restores backed-up shortcuts.

**Scope.** The integrated projection workshop is available. Startup leaves the Studio 3D session extension disabled. Its separation remains future work. Supply your own game and vehicle assets. Personal model compatibility depends on materials and UV mapping. Case-sensitive volumes are partially qualified. Linux and macOS remain unqualified. No new general in-game qualification was performed.

**Distribution et sources / Distribution and sources.** L’installateur, les sources ODL et tierces, les licences et les empreintes sont distribués ensemble. The installer, corresponding sources, licences and checksums are distributed together. [GitHub V1.0.1](https://github.com/LeSireDeGrave/OpenDarkLivery/releases/tag/v1.0.1) · [GPL-3.0-or-later](../LICENSE)
