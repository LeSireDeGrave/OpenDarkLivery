# OpenDarkLivery 1.0.0-rc.1

Fabrication Windows locale du 16 décembre 2026. La RC intègre les modes 2D, Partagé et 3D dans Avalonia. Zhonghua Zidantou et Formula K utilisent les premiers profils qualifiés. Le parc local s’enrichit par ajout de dossiers de profils. [Contrat des profils](ODL-STUDIO-PROFILS.md) · [Format des projections](ODL-PROJECTIONS-V1.md)

## Reconstruction

Exécuter Scripts/Construire-StudioRC.ps1 avec .NET 10 sur Windows, le cache NuGet correspondant aux fichiers de verrouillage, GCC UCRT64 et ses en-têtes libpng, et le SDK WebView2 1.0.2903.40 extrait. Le script appelle StudioRuntime.py. Les sources Python du moteur, le noyau C/OpenMP, le noyau OpenCL, les adaptateurs, les profils et le rendu ODL sont versionnés avec leurs empreintes. Le build normal recompile cpu.dll et perspective.dll à partir du noyau versionné. WebView2 Runtime est fourni par Windows. Les notices font partie de la fabrication.

Le paramètre LocalStudioInputs désigne un dossier contenant les entrées de parc et les dépendances d’exécution locales dont les chemins et empreintes figurent dans Preparation/ODG-Reprise/StudioProduct/Runtime/manifest.json. Sur le poste qualifié, les dossiers d’installation de la RC ou de 007C fournissent ces entrées. Le paramètre StudioSdk permet d’indiquer un autre emplacement du SDK local. Le binaire Python de référence est Python 3.12.14, avec NumPy 2.3.5 et Pillow 12.3.0. Le chargeur Three.js et ses dépendances proviennent de la copie locale décrite par le manifeste. Le paquet n’inclut aucun véhicule ou autre ressource locale dont la redistribution serait à établir. Les textures et projets de qualification restent nécessaires pour reproduire exactement la recette. Les crédits et conditions sont détaillés dans le dossier Notices du runtime source.

La reconstruction de référence peut réutiliser les deux DLL natives locales vérifiées par empreinte avec le paramètre ReferenceInstallee. Cette option rétablit aussi la révision source portée par le binaire installé. Elle sert à comparer à la fabrication historique. Le build ordinaire embarque la révision du dépôt depuis lequel il est exécuté.

## Qualification

La fabrication installée a passé 568 tests généraux plus 9 tests de bibliothèque graphique et de palettes. Les dossiers de preuve sont dans E:/OpenDarkLivery/Development/qualification/StudioRC1. Le banc Avalonia a vérifié la projection, les protections, l’historique, la prévisualisation et la fermeture d’onglet. Deux gestes Zhonghua ont été exercés par le repli synthétique. Les témoins 2D Oreca, Corvette et Peugeot ont été relus. La réouverture des deux projets 007C dans la RC conserve les identifiants de projection et les DDS.

Le banc de portabilité utilise ODL_007C_PROOF avec un dossier neuf, ODL_DEMO avec le profil et ODL_DEMO_OPEN avec une copie du projet natif 007C. Le banc intégré reconnaît aussi ODL_LAYOUT. Les témoins externes utilisés par la qualification générale sont les mêmes que ceux de la fabrication installée. Les tests supplémentaires de bibliothèque et de palettes sont sous Preparation/ODG-Reprise/Tests et Integration/Studio007C/Complements.targets. Verifier-StudioRC.py compare les résultats, les fichiers de projet et les DDS après exécution des recettes.

La RC est installée localement avec une copie du profil utilisateur. Les scripts de qualification documentent la sauvegarde du raccourci Bureau et la restauration de l’ancien lanceur. Aucun paquet public. Les exports d’intervention restent incomplets selon GLOBAL-AI-TIME-001, faute de bornes attestées.


## Concordance avec la fabrication installée

La recompilation a reproduit la section de code intermédiaire .NET, les métadonnées hors identifiant de module et les ressources embarquées. Les fichiers PE complets diffèrent dans les données de débogage et d’identification de compilation. L’empreinte de la DLL installée est 9f3b900a85151c93661a60e981f201dd9261a9695e1a46830adfa529f908be01. Les 56 sources d’exécution versionnées et les 1 347 entrées locales concordent avec les fichiers installés. Les DLL natives recompilées passent les deux références de projection 007C avec les mêmes empreintes de composite et de DDS.

Qualification/V1-2D/Verifier-AssemblageRC.py permet de reproduire la comparaison de la charge utile .NET.

Pour compiler la suite de typographie, fournir la police DejaVu Sans de test au chemin Preparation/ODG-Reprise/Tests/Fixtures/Typography/DejaVuSans.ttf, SHA-256 7da195a74c55bef988d0d48f9508bd5d849425c1770dba5d7bfc6ce9ed848954. La licence accompagne cette entrée. Pour la comparaison binaire, extraire l’arbre avec core.autocrlf=false afin de préserver les fins de ligne des ressources embarquées.
