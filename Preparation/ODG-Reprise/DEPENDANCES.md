# Dépendances OpenDarkLivery

## Avalonia 12.2.2 officiel

ODL utilise Avalonia.Skia 12.2.2 depuis NuGet.org. Le commit amont
`544998eebf83ef4682b3201b40118a5554f9a69d` intègre le correctif de durée
de vie des flux de police dans `SkiaTypeface.TryGetStream`. Les empreintes
du paquet, de la DLL restaurée et de la DLL de sortie sont vérifiées selon
ODG-AVALONIA-UNIFICATION-001 (intégration ODG `0d2aa7f`).

## Migration historique du 20 décembre 2026

La candidate .NET 10 utilise Avalonia 12.2.2 et Avalonia.Skia 12.2.2.1-odg.1.
Les verrous Candidate, NativeDesktop et OpenDarkLivery.Tests ont été alignés.
Les restaurations verrouillées de ces tests, de Qualification/V1-2D et de Studio3D
ont réussi avec les paquets locaux. La compilation Release ciblée a réussi sans
erreur ni avertissement.

## Restauration exacte

Utiliser le SDK .NET 10. Pour VectorCore, fournir l'archive exacte dans le flux local.
Sa reconstruction requiert le SDK 10.0.400, Python 3.11 ou ultérieur et Git.
Lancer `python Scripts/prepare_nuget_dependencies.py` puis
`dotnet restore Qualification/V1-2D/qualification.csproj --locked-mode`.
Le flux local ignoré est `artifacts/odl-bascule-008/restore/exact`.
Le dépôt seul ne contient ni ces paquets ni les ressources privées du Studio.

| Archive | SHA-256 |
| --- | --- |
| `Avalonia.Skia.12.2.2.nupkg` | `84aba338c243c84446eb3711bf9c20a77ab34072c0c8e22889952c29f8762731` |
| `OpenDark.VectorCore.0.1.0-advancedcompact001.1.nupkg` | `20986a856adaebfbd080ea2f542bea1617c9259b19ee5a57fddef12ef0f03f43` |

## Recette historique de la variante privée Skia

Décompresser les [sources Avalonia MIT](https://github.com/AvaloniaUI/Avalonia/tree/544998eebf83ef4682b3201b40118a5554f9a69d)
et définir `ODL_AVALONIA_SOURCE` sur leur racine. Exécuter
`python Scripts/prepare_nuget_dependencies.py --rebuild-skia`.
La recette de `Scripts/AvaloniaSkia` conserve la signature publique, la licence et
la provenance. Le correctif historique de durée de vie du flux des polices figure
déjà dans cette révision. Ne pas réappliquer le patch documentaire.

Le paquet de travail reste sous `artifacts/skia-rebuild/feed`. La reconstruction
locale a produit une DLL différente avec des informations de débogage intégrées
différentes. Elle ne remplace pas l’archive verrouillée. Pour adopter un nouveau
paquet, le versionner séparément et requalifier son empreinte et les verrous.

## VectorCore

VectorCore est reconstruit avec la recette du [commit 3fdee90](https://github.com/LeSireDeGrave/OpenDark.VectorCore/tree/3fdee9000967a8fcc1b7f5db0d382c0309d079a4).
Le paquet GPL-3.0-or-later contient les sources correspondantes, les notices
et la recette. Il utilise .NET 10 sans dépendance NuGet à l’exécution.
La normalisation des dates ZIP reproduit l’archive exacte déjà verrouillée.

Les paquets restent hors Git. Le script s’arrête si un octet diffère des
versions qualifiées. Voir les [notices](Notices/README.md) et les
[instructions de compilation](../../README.md#compiler-et-lancer).
