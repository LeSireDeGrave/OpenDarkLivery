# Variante ODG de PdfPig.Rendering.Skia

Base exacte : **PdfPig.Rendering.Skia 0.1.16.4**, commit upstream **e4476d80f98bf1a5a7cd6f7d45fb7c2afe10ec11**, déclaré dans le nuspec du package précédemment utilisé par ODG.

Source : https://github.com/BobLd/PdfPig.Rendering.Skia/tree/e4476d80f98bf1a5a7cd6f7d45fb7c2afe10ec11
Archive de référence : https://codeload.github.com/BobLd/PdfPig.Rendering.Skia/zip/e4476d80f98bf1a5a7cd6f7d45fb7c2afe10ec11

Les fichiers C# de la bibliothèque ont été conservés avec leurs en-têtes de copyright/licence. `LICENSE` et `NOTICE` sont les copies byte-à-byte des fichiers upstream `LICENSE.txt` et `NOTICE.txt`. Licence Apache-2.0 ; les contributions ODG de ce dossier sont également sous Apache-2.0. Les tests, benchmarks, images de documentation et clé de signature upstream ne sont pas redistribués ici.

`upstream-sha256.json` conserve les empreintes des sources C# originales. `upstream.patch` expose les changements de source (hors BOM et fins de ligne) et la différence de projet. Les sources upstream inchangées restent byte-à-byte identiques. Aucun téléchargement n’est nécessaire pendant le build, en dehors du restore NuGet habituel.

## Changements contrôlés

| Fichier upstream modifié | Justification |
|---|---|
| `Helpers/SkiaExtensions.cs` | Répétition complète des motifs impairs, conservation des zéros valides et de la phase réelle ; refus des motifs invalides. |
| `Helpers/SkiaFontCache.Font.cs` | Résolveur de police fourni par la politique ODG, sans substitution ultérieure ; annotation nullable existante. |
| `Helpers/SkiaFontCache.Type3.cs` | Comptabilisation des opérations de glyphes Type3 dans le budget de rendu. |
| `Helpers/SkiaImageExtensions.cs` | Deux annotations nullable de TryGet, sans changement de traitement image. |
| `Helpers/SKPaintCache.cs` | Miter dans la peinture et la clé de cache ; phase réelle dans la clé des pointillés ; annotations nullable existantes. |
| `PatternAwareColorSpaceContext.cs` | Deux annotations nullable aux délégations déjà protégées, sans changement de couleur. |
| `SkiaPageFactory.cs` | Raccord du résolveur contrôlé et du parseur qui conserve la phase réelle des pointillés. |
| `SkiaStreamProcessor.cs` | Budgets de ressources/pile, refus de pile déséquilibrée, validation Miter et propagation de /ML et /D. |
| `SkiaStreamProcessor.Glyph.cs` | Miter sur les traits de glyphes ; suppression du hinting à un em avant la matrice PDF sous politique contrôlée ; annotations nullable existantes. |
| `SkiaStreamProcessor.Image.cs` | Budgets avant décodage, propagation des erreurs et suppression du rectangle de diagnostic DEBUG dans le parcours ODG ; propriété BoundingBox non obsolète. |
| `SkiaStreamProcessor.Path.cs` | Miter pour les peintures de chemins, dont le remplissage/trait composé ; enveloppe de trait pour les minuscules contours fermés du PDF réel Paint Rack ; annotations nullable existantes. |
| `SkiaStreamProcessor.Shading.cs` | Miter du trait à dégradé et enveloppe exacte du trait à motif (caps, pointillés, phase compris). Aucun changement des algorithmes de dégradé. |
| `SkiaStreamProcessor.SoftMask.cs` | Budget avant allocation de la surface du masque. |

Deux fichiers de source sont ajoutés :

- `ISkiaRenderPolicy.cs` : contrat de résolution exacte des polices et de budgets, implémenté par ODG. Le cache prend possession des SKTypeface retournées. En cas de refus, aucune recherche de substitution ne suit.
- `PdfDashPattern.cs` : parseur d’opérateurs `d` et gestion de `/D` préservant une phase double. PdfPig 0.1.16 expose seulement une phase entière ; une association faible à chaque tableau immuable conserve la valeur réelle pendant les copies d’états graphiques. Aucun fichier PDF n’est réécrit et aucune ABI PdfPig n’est modifiée.

Les annotations nullable corrigent uniquement les diagnostics du code upstream recompilé avec le SDK ODG. Aucun avertissement n’est désactivé globalement.

## Intégration et distribution

Le ProjectReference remplace le PackageReference du renderer. Identité locale : `0.1.16.4-odg.1`, assemblage `UglyToad.PdfPig.Rendering.Skia`, compilation .NET 10 comme ODG. La variante n’utilise pas la clé de signature upstream et n’est pas publiée comme package upstream. L’ancien projet multi-cible est remplacé par un projet local ciblant le framework de l’application, sans scripts de téléchargement ni nouvelle compilation native.

Les six dépendances du renderer et leurs versions sont conservées : PdfPig 0.1.16 ; PdfPig.Filters.Dct.JpegLibrary 0.1.16.1 ; PdfPig.Filters.Jbig2.PdfboxJbig2 0.1.16.1 ; PdfPig.Filters.Jpx.OpenJpeg 0.1.16 ; SkiaSharp 3.119.4 ; SkiaSharp.HarfBuzz 3.119.4. ODG conserve HarfBuzzSharp.NativeAssets.Linux 8.3.1.5 déjà présent dans le socle PDF. Aucun nouveau moteur PDF ni nouvelle dépendance native.

`LICENSE`, `NOTICE` et ce document sont copiés dans les sorties build/publish sous `ThirdParty/PdfPig.Rendering.Skia/`. Les dépendances natives finales et les mesures du publish sont consignées dans le rapport ODG du lot.

La résolution contrôlée côté ODG utilise les programmes de fontes fournis par Avalonia sur chaque OS, vérifie famille, PostScript, graisse, inclinaison, absence de simulation et couverture des glyphes. La résolution exacte recherche le nom PostScript vérifié sans table d’alias par famille. Le mode strict refuse une fonte non fiable. Une substitution raster exige une famille explicitement choisie et un avertissement présenté avant application ; la police exacte garde toujours la priorité. Aucune fonte Helvetica propriétaire n’est incluse. Les fonctions de conversion vectorielle et `PdfHelveticaOutlines` restent indépendantes de cette résolution raster.

## Validation

Les tests ODG `PdfRasterTests`, les parcours `UiCommandSmokeTests.PdfRaster`, `NativePathCapsMatchPixelsHitAndCommands` et `NativeAndSvgDashPixelsOffsetHitAndPersistence` couvrent les corrections. Le rapport `Docs/ODG-PDF-RENDERER-001.md` consigne la validation automatisée Windows, la recette native macOS confirmée par l’utilisateur et la qualification native Linux NON RÉALISÉE / NON CERTIFIÉE. Un build Windows ou une résolution simulée absente ne constitue pas une exécution native sur ces OS.

## Mise à jour upstream future

1. Identifier la version NuGet et son commit source exact ; conserver le nuspec et l’archive utilisés comme preuve.
2. Comparer les sources à `upstream-sha256.json` et examiner chaque hunk de `upstream.patch` ; retirer un correctif local seulement si son scénario de non-régression passe avec upstream.
3. Réappliquer uniquement les différences encore nécessaires : résolution contrôlée, budgets, Miter, phase réelle des pointillés et petits contours fermés. Ne pas importer les tests/benchmarks volumineux upstream dans l’application.
4. Conserver copyright, LICENSE et NOTICE ; régénérer les empreintes, le patch et ce journal de raisons. Examiner les changements de dépendances et de packaging avant adoption.
5. Exécuter restore/build/publish et les tests PDF/renderer, Helvetica, Miter/StrokeStyle, Raster, BASIC/conversions, Smoke UI et suite complète. Comparer à HEAD, puis qualifier nativement Windows, Linux et macOS avec polices présentes/absentes et corpus réel.
6. Mesurer le delta de DLL et les assets natifs publiés. Toute nouvelle dépendance ou extension de périmètre doit être décidée explicitement avant le remplacement de la variante.
