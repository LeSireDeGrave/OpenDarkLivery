# Studio 3D facultatif

`Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj` compile le socle UV,
les six profils de simulateurs et la persistance ODL V6. Le décodeur des UV
incorporés permet de reproduire le débordement à l’export des projets
existants, y compris lorsque leurs atlas sont compressés avec meshoptimizer.

`Preparation/ODG-Reprise/Studio3D/OpenDarkLivery.Studio3D.csproj` compile le
Studio avec le shell partagé. Le paquet contient les moteurs de rendu, la
reconstruction, Model Finder, les opérations géométriques sur les UV,
l’export de maillages, la bibliothèque automobile et le Studio Photo et Vidéo.
Sur Windows x64, xatlas et sa notice MIT accompagnent le paquet.

Construire le paquet depuis la racine du dépôt sous Windows.

```powershell
.\Scripts\Invoke-OdlDev.ps1 msbuild Preparation/ODG-Reprise/Studio3D/OpenDarkLivery.Studio3D.csproj -t:PackageStudio3D -p:Configuration=Release
```

Le fichier `odl.studio3d.zip` se trouve dans la sortie du projet Studio.
Dans **Extensions → Gérer les extensions**, installer le paquet et lire ses
capacités. Le Studio reste désactivé après l’installation. Cliquer sur
**Activer**, puis relancer ODL. La désactivation prend également effet au
prochain lancement. ODL vérifie l’empreinte approuvée avant de charger le paquet.
