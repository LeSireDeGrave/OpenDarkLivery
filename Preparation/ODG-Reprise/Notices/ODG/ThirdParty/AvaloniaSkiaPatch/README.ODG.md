# Avalonia.Skia corrigé pour ODG

La variante **12.1.1.1-odg.3** cible uniquement le framework ODG `net10.0`.
Le même backend fonctionne sur Windows, Linux et macOS. Aucune branche OS ajoutée.
Avalonia reste en 12.1.1 et SkiaSharp en 3.119.4.

Le paquet du feed local est versionné. `NuGet.config` impose sa source pour
`Avalonia.Skia`; le reste vient de nuget.org. Le cache writable est
`artifacts/nuget-packages`, avec réutilisation read-only de `~/.nuget/packages`.
La restauration est nécessaire uniquement à la construction. Aucun téléchargement runtime.
Les empreintes sont contrôlées avant compilation et sur la DLL de sortie.

La licence MIT et la provenance se trouvent ici et à l'intérieur du paquet.
Le seul changement upstream est le `using` du flux natif dans
`src/Skia/Avalonia.Skia/SkiaTypeface.cs`. La clé publique et l'identité d'assembly
sont conservées par public signing ; la signature ne provient pas d'Avalonia.

## Vérifier et reconstruire

À la racine du dépôt, Python 3 (bibliothèque standard) et .NET SDK **10.0.400** :

```sh
python3 Tools/AvaloniaSkiaPatch/prepare.py --verify
python3 Tools/AvaloniaSkiaPatch/prepare.py --rebuild
```

La première commande vérifie le paquet versionné sans réseau. La seconde récupère,
si absent, l'archive officielle verrouillée, vérifie son SHA-256, extrait uniquement
le backend et sa clé publique/licence, applique exactement une modification,
construit uniquement ce backend et exige la même empreinte finale. Les dépendances
existantes doivent être restaurables (cache ou réseau de construction).

`source.lock.json` fixe source, SDK, version, date ZIP et empreintes.
Le ZIP est canonique (noms, ordre, dates, stockage sans compression variable).
L'InformationalVersion ne dépend pas du commit ODG. Pour une future variante,
augmenter sa version **et sa date ZIP verrouillée** : MSBuild doit recopier la DLL
même si sa taille reste identique. Ne jamais modifier une variante déjà distribuée.

## Retrait

Lorsqu'une version officielle compatible inclut le correctif, remplacer la
référence explicite par le paquet officiel, retirer le mapping/feed/recette et
contrôles d'empreintes propres à la variante, puis qualifier le processus enfant
et fonts/PDF/SVG/CDR/preview sur Windows, Linux et macOS avant suppression définitive.
L'optimisation du resolver ODG reste indépendante du patch backend.
