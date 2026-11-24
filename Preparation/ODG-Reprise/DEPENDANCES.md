# Dépendances OpenDarkLivery

La candidate cible .NET 10 et Avalonia 12.1.1. Le projet et ses lockfiles fixent
les versions de l’interface, du moteur graphique, de SkiaSharp, de Clipper2,
des importeurs et du rendu PDF. Les contrats documentaires, le SDK de plugins
et le rendu PdfPig Skia sont référencés comme projets sources.

## Paquets graphiques à fournir

Obtenir auprès du mainteneur les deux packages exacts ci-dessous et placer les
archives dans `artifacts/odl-bascule-008/restore/exact/`, à la racine du dépôt.
Les configurations NuGet de la solution et de la candidate dirigent ces noms
vers ce dossier. NuGet.org fournit les autres packages.

| Archive | SHA-256 |
| --- | --- |
| `Avalonia.Skia.12.1.1.1-odg.3.nupkg` | `da5cd287929ada0b601291dbbaa1a3194fd40205fca507aa542e90dc18c66dc6` |
| `OpenDark.VectorCore.0.1.0-advancedcompact001.1.nupkg` | `20986a856adaebfbd080ea2f542bea1617c9259b19ee5a57fddef12ef0f03f43` |

Ces archives restent hors Git. Un clone seul ne suffit donc pas à restaurer la
candidate. Les [notices](Notices/README.md) préservent les déclarations de
licence disponibles pour les composants repris. Voir les
[instructions de compilation](../../README.md#compiler-et-lancer).
