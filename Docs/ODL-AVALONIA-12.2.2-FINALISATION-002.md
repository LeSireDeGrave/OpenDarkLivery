# Déploiement du Studio sous Avalonia 12.2.2

La première mise à jour remplaçait Application intégralement. Le contrôle
de compilation exigeait le SDK et le catalogue, ce qui laissait passer un
runtime incomplet. Le déploiement générique recopiait seulement des dossiers
entiers absents. Il ne fusionnait pas les ressources manquantes sous Engine
et Parc-local déjà présents. La jonction de local009 vers le parc actif
perdait alors sa cible.

## Préparer une mise à jour Windows

1. Préparer les [paquets verrouillés](../Preparation/ODG-Reprise/DEPENDANCES.md),
   le SDK WebView2 et les entrées locales du manifeste Studio. Le parc privé
   reste hors du dépôt et des sorties de compilation.
2. Fermer ODL après enregistrement. Utiliser le script du dépôt depuis sa racine.
   Les paramètres d’installation sont facultatifs pour une compilation seule.

```powershell
$active = 'E:\OpenDarkLivery\Installations\1.0.0-rc.1\Application'
$store = 'E:\OpenDarkLivery\StudioData\vehicles'
.\Scripts\Construire-StudioRC.ps1 -InstallApplication $active -VehicleStore $store
```

Pour déployer une compilation déjà prête, utiliser directement
`Scripts/Install-OdlStudio.ps1 -Candidate $candidate -Application $active -VehicleStore $store -RequireQualification`.
Le paramètre facultatif `-Recovery` désigne un ancien dossier Application
à utiliser comme source complémentaire. Ne jamais copier ses DLL de bureau.

Le script prépare un dossier voisin, complète les fichiers absents dans
les répertoires techniques, récupère les répertoires de véhicules et relie
`Parc-local/vehicles` au magasin externe. Il conserve les fichiers existants
du magasin. En cas de conflit de taille, examiner les deux versions avant
de reprendre. Ce contrôle de disponibilité ne vérifie pas chaque contenu.
Le profil, les bibliothèques et projets externes et les raccourcis restent
en place. Les données privées ne doivent pas être placées dans les sorties
de fabrication. Le script conserve Application sous un nom horodaté.
Pour revenir en arrière, fermer ODL, renommer Application pour la conserver
puis remettre le dossier sauvegardé à son emplacement d’origine. Conserver
aussi le magasin externe lorsque la sauvegarde utilise une jonction.

## Ressources et limites

Le Studio utilise le catalogue, les profils, les fichiers de géométrie,
les textures, les cartes UV et les composants de rendu. La projection utilise
le Python embarqué et `worker.py`. Le script `qualification/capture.py`
sert aux contrôles. Le SDK .NET, le SDK WebView2 et le compilateur natif
servent à la fabrication. Le navigateur embarqué utilise le runtime WebView2.

Le dernier contrôle de restauration porte sur les chemins et la taille
des fichiers du parc. La vérification visuelle et fonctionnelle de chaque
simulateur reste distincte. Aucune campagne globale n’a été relancée.

Le 20 décembre 2026, 777 dossiers ont été récupérés. Le raccourci officiel
a lancé l’installation corrigée avec un profil de contrôle isolé. Le Studio
a ouvert la Corvette C7 Stingray du profil Assetto Corsa 2014, confirmé
la réception de la texture et la réponse de la caméra, puis produit la
capture et terminé avec le code 0. La jonction de local009 retrouve le
profil témoin. Ces contrôles ne qualifient pas le rendu en jeu.
