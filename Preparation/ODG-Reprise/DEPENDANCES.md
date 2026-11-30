# Dépendances OpenDarkLivery

La candidate cible .NET 10 et Avalonia 12.1.1. Le projet et ses lockfiles fixent
les versions de l’interface, du moteur graphique, de SkiaSharp, de Clipper2,
des importeurs et du rendu PDF. Les contrats documentaires, le SDK de plugins
et le rendu PdfPig Skia sont référencés comme projets sources.

## Préparer les paquets graphiques

Installer le SDK .NET **10.0.400**, Git et Python 3.11 ou ultérieur. Configurer
l’accès Git aux dépôts privés OpenDarkGrave et OpenDark.VectorCore. Depuis la
racine d’ODL, exécuter `python Scripts/prepare_nuget_dependencies.py` avant la
restauration verrouillée. Git utilise l’authentification déjà configurée sur
le poste.

Le script vérifie les empreintes des paquets et alimente le flux local ignoré
`artifacts/odl-bascule-008/restore/exact/`. Les deux configurations NuGet y
dirigent uniquement ces paquets. NuGet.org fournit les autres dépendances.

| Archive | SHA-256 |
| --- | --- |
| `Avalonia.Skia.12.1.1.1-odg.3.nupkg` | `da5cd287929ada0b601291dbbaa1a3194fd40205fca507aa542e90dc18c66dc6` |
| `OpenDark.VectorCore.0.1.0-advancedcompact001.1.nupkg` | `20986a856adaebfbd080ea2f542bea1617c9259b19ee5a57fddef12ef0f03f43` |

Avalonia.Skia dérive du [commit Avalonia e33eaed](https://github.com/AvaloniaUI/Avalonia/tree/e33eaed9c106846b200680751022385d9cc5dc6f).
Le paquet MIT est lu depuis le [commit OpenDarkGrave 504ed7f](https://github.com/LeSireDeGrave/OpenDarkGrave/tree/504ed7f6e105127893a169fa622443b8f037b320/Tools/AvaloniaSkiaPatch).
Il contient le correctif de durée de vie du flux des polices, les mentions
MIT et la provenance. Il référence Avalonia 12.1.1, HarfBuzzSharp 8.3.1.3 et
SkiaSharp 3.119.4, ainsi que leurs ressources natives Linux et WebAssembly.
Les versions résolues par ODL figurent dans `packages.lock.json`.

VectorCore est reconstruit avec la recette du [commit 3fdee90](https://github.com/LeSireDeGrave/OpenDark.VectorCore/tree/3fdee9000967a8fcc1b7f5db0d382c0309d079a4).
Le paquet GPL-3.0-or-later contient les sources correspondantes, les notices
et la recette. Il utilise .NET 10 sans dépendance NuGet à l’exécution.
La normalisation des dates ZIP reproduit l’archive exacte déjà verrouillée.

Les paquets restent hors Git. Le script s’arrête si un octet diffère des
versions qualifiées. Voir les [notices](Notices/README.md) et les
[instructions de compilation](../../README.md#compiler-et-lancer).
