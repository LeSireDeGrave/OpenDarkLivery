# OpenDarkLivery

OpenDarkLivery est un éditeur de livrées de course sous .NET 10 et Avalonia. La
[candidate produit](Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj) utilise
le canvas et les outils vectoriels issus d’OpenDarkGrave.

- Édition par calques et groupes, Vitrail, texte, images et courbes vectorielles.
- Ouverture de projets `.odl` V1 et V2 et création de livrées `.odl` V3.
- Placement sur guide UV, bibliothèque locale et aperçu 3D à partir d’un maillage
  fourni par l’utilisateur.
- Préflight, export et transfert local selon les formats pris en charge par
  chaque profil de jeu.
- Thèmes **Système**, **Clair** Rallye et **Sport** Racing.

## Compiler et lancer

Installer le SDK .NET 10 et mettre à disposition les deux [paquets graphiques
spécifiques](Preparation/ODG-Reprise/DEPENDANCES.md). Depuis la racine du dépôt :

```powershell
dotnet restore OpenDarkLivery.slnx --locked-mode
dotnet build OpenDarkLivery.slnx -c Release --no-restore -p:UsedAvaloniaProducts=
dotnet run --project Preparation/ODG-Reprise/OpenDarkLivery.Candidate.csproj -c Release --no-build --no-restore
```

[Architecture et prise en charge des jeux](Docs/ODL-ARCHITECTURE.md) ·
[Contrat ODL V2](Preparation/ODG-Reprise/ODL-V2-CONTRAT.md) ·
[Licences et notices](Docs/THIRD_PARTY_NOTICES.md)

OpenDarkLivery est distribué sous GPL-3.0-or-later. [Licence](LICENSE)
