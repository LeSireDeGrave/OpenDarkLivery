# Référence 2D 1.0.0-stabilisation001

Ce dossier conserve le banc de la [stabilisation](../../Docs/ODL-V1-STABILISATION-001.md). Les six sources locales proviennent du banc qualifié, y compris les extraits 2D des fichiers mixtes. Le projet utilise des chemins relatifs. Le projet historique avec Studio reste séparé. Les 567 cas 2D et les 78 cas suspendus sont identifiés dans la matrice du rapport.

## Reconstruction sous Windows x64

Utiliser un arbre Git propre, le SDK 10.0.400, le compilateur UCRT64 indiqué dans OpenDarkLivery.Desktop.props et le cache NuGet vérifié. Réserver un dossier de travail vide sur E, hors de l’installation et du dépôt. Les versions et empreintes de contenu sont verrouillées dans les fichiers packages.lock.json. Les paquets locaux Avalonia.Skia 12.1.1.1-odg.3 et OpenDark.VectorCore 0.1.0-advancedcompact001.1 sont indispensables. Leurs notices se trouvent sous Preparation/ODG-Reprise/Notices/ODG/ThirdParty. Le dépôt ne contient pas les archives binaires du cache.

Depuis la racine, définir $work, $packages et $fallback avec les chemins absolus du travail, du cache et du cache de secours. Pour une comparaison à la livraison, restituer les fins de ligne de fabrication dans une copie temporaire à partir de entrees.csv. La colonne LfRows numérote à partir de 1 les lignes terminées par LF seul dans les deux fichiers mixtes. Vérifier les SHA-256 avant compilation. Ces différences sont neutralisées par Git avec core.autocrlf=true.

```powershell
$project = 'Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj'
$opts = @("-p:OdlArtifactsRoot=$work/art/", "-p:RestorePackagesPath=$packages", "-p:RestoreFallbackFolders=$fallback")
dotnet restore $project @opts --locked-mode --source $packages -p:NuGetAudit=false
dotnet build $project @opts --no-restore -c Release -t:Rebuild "-p:OutDir=$work/out/"
```

Le manifeste release-102.csv décrit uniquement les fichiers distribués. Les PDB sont des sorties de développement. Pour retrouver les octets historiques, conserver la date UTC du projet, le commit de départ 6ab10a60bc0b03d6ceb083cffe4030c51a9b5d0b pour RepositoryCommit et ce même SHA suivi de .local pour SourceRevisionId. Reproduire les chemins de compilation et le document Source Link de la fabrication. Une compilation portant le nouveau SHA identifie un autre module déterministe.

## Banc et ressources externes

Pour le banc, utiliser qualification.csproj dans ce dossier avec les mêmes options et un autre OutDir. Fournir séparément dans Preparation/ODG-Reprise/Tests/Fixtures/Typography les fichiers DejaVuSans.ttf et LICENSE.txt ensemble. Leurs SHA-256 sont respectivement 7DA195A74C55BEF988D0D48F9508BD5D849425C1770DBA5D7BFC6CE9ED848954 et F88D5294AF5A772F9114EB385009E3478D62B21F3E5BBC34D159D328047C8867. La police est requise par le banc uniquement. Recopier les 102 fichiers qualifiés dans la sortie du banc après compilation et vérifier leurs empreintes avant VSTest.

Définir ODL_REPRISE_OUTPUT_BASE dans un espace isolé. Les compléments utilisent BASE_A et BASE_B pour deux projets distincts, AC_BEFORE et AC_AFTER pour les deux textures AC, PMR_CURRENT et PMR_BEFORE pour les états PMR. Les 41 recettes conditionnelles nécessitent leurs données externes. Le fichier commandes.txt et les TRX du dossier local de stabilisation documentent les profils utilisés. Remplacer tous les chemins de sortie par des dossiers vierges. Un retour anticipé sans ressource ne constitue pas une preuve. Les projets privés, les ressources des jeux, les captures et les originaux de recette restent hors Git.
