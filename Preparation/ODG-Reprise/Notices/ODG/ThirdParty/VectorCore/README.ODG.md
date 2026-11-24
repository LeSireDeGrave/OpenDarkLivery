# ADVANCED-COMPACT-DELIVERY-001 - package actif

OpenDark.VectorCore 0.1.0-advancedcompact001.1, sources publiees au commit
3fdee9000967a8fcc1b7f5db0d382c0309d079a4. Version et empreintes imposees par
Tools/VectorCore/package.props et package.json ; package autonome dans feed/.
Les packages historiques restent conserves sans remplacement.

Build normal, Windows/Linux/macOS avec SDK .NET 10 :
`dotnet build OpenDarkGrave.csproj -c Release --configfile NuGet.Config`.
Aucun bootstrap depuis un clone voisin, aucune DLL manuelle ni chemin E: requis.
Advanced reste le traitement par defaut ; Advanced optimise reste experimental
non certifie, sans autorisation automatique machine. Profils certifies inchanges.
Recettes natives Linux/macOS de cette livraison : non executees.
Details et controles : Docs/ODG-HANDOFF.md (etat courant en tete).

--- Historique conserve ci-dessous ---

# CORNERGIT001 — adoption locale du package lié au commit publié

Package actif : OpenDark.VectorCore0.1.0-cornergit.1, version exacte imposée
par Tools/VectorCore/package.props et package.json. Feed relatif : feed/.
Source : https://github.com/LeSireDeGrave/OpenDark.VectorCore.git,
commit eb557e7b7915b11d62c42792d3cdccd0ed1dc254, arbre47abe1c5d37c1a1673707789d345931ba26eafbb.
SHA nupkg :1B000358045337558ECF352BD0B1FF05CE45C4C361BEF11AD76BB9B1EEAD2027.
SHA DLL :A785F164348D7F47C3197DFFA79F171D081B3E91B8ED2CD4F0EE0B8A0F4B10D6.
Corner est explicite et décoché par défaut ; QP6 conserve son contrat historique.
Ce changement de packaging ne corrige pas les inflexions de Contours Smooth001.

Bootstrap : python -B Tools/VectorCore/bootstrap-feed.py <package autorisé>.
Restore : dotnet restore OpenDarkGrave.csproj --configfile NuGet.Config.
Les candidats/packages précédents restent immuables dans feed/ et le manifeste.
corner001.1 reste un snapshot local sourceCommit=null dans son entrée historique.
Rapport : Docs/ODG-VECTORCORE-CORNERGIT-ADOPTION-001.md.
Aucun commit/push ODG dans ce lot ; récupération depuis un clone ODG publié
et recettes natives Linux/macOS non qualifiées. Historiques intégraux ci-dessous.

---

# CORNER001 ? adoption locale exp?rimentale, 31 octobre 2026

Package actif OpenDark.VectorCore 0.1.0-corner001.1, version exacte et empreintes
impos?es par Tools/VectorCore/package.props et package.json. Candidat local
non publi?, sourceCommit=null ; la base Git Core ne d?crit pas ses sources
non committ?es. PERF2S/PERF001/QP5B sont conserv?s sans remplacement dans feed/.
L'option ? Pr?server les angles nets ? reste d?coch?e par d?faut. QP6 reste
sur son profil historique, avec contr?le d'identit? stricte.

Bootstrap : python -B Tools/VectorCore/bootstrap-feed.py <candidat autoris?>.
Restauration : dotnet restore OpenDarkGrave.csproj --configfile NuGet.config.
Rapport : Docs/ODG-VECTORCORE-CORNER-ADOPTION-001.md.
Aucun commit/push/publication ; disponibilit? depuis un clone publi? et recettes
natives Linux/macOS non qualifi?es. Historiques int?graux ci-dessous.

---

# État du feed dans la consolidation PERF2S

Le package actif du commit contenant cette section est
`OpenDark.VectorCore 0.1.0-perf2s.1`. Les archives exactes PERF2S, PERF001 et QP5B
font partie de l'arbre consolidé ; aucune dépendance au clone Windows voisin.
Les empreintes imposées se trouvent dans `Tools/VectorCore/package.props`.
La restauration isolée, les tests et le protocole de contrôle du clone GitHub
sont décrits dans [le rapport courant](../../../Docs/ODG-GLOBAL-CONSOLIDATION-PERF2S-001.md).
Recette visuelle Windows 11 acceptée par l'utilisateur ; objectif <2 s non atteint.
Les recettes natives Linux/macOS restent à exécuter. Les sections suivantes
conservent intégralement leurs statuts historiques d'intégration locale.

---

# PERF2S — intégration locale ODG-VECTORCORE-PERF-2S-INTEGRATION-001

Package courant : `feed/OpenDark.VectorCore.0.1.0-perf2s.1.nupkg`.
SHA-256 nupkg : `6d365ba58ae43db6ebfb6d9e8bd2977aea44d4360f816a64901b65bcf36bfa81`.
SHA-256 DLL : `00555a0f37d1b406ce44a430d560f8334ddc2a5a2fe5a1598fdf9eb758880b90`.
Version informative : `0.1.0-perf2s.1+f6d59b9eff2cdedd5884c7eba07b664ddeaf4c45`.
Source publiée : `f6d59b9eff2cdedd5884c7eba07b664ddeaf4c45`. .NET 10, runtime BCL seul.

Le feed relatif contient le candidat exact ; QP5B et PERF001 restent immuables.
Les propriétés MSBuild contrôlent le package et les DLL restaurée/de sortie.
Bootstrap : `python -B Tools/VectorCore/bootstrap-feed.py <package autorisé>`.
Restore : `dotnet restore OpenDarkGrave.csproj --configfile NuGet.config`.
Build : `dotnet build OpenDarkGrave.csproj -c Release --no-restore`.
Historique reste le défaut, Advanced est un choix explicite. VC-006B inactif.
Aucun commit/push de ce lot : la récupération depuis le clone ODG publié devra
être vérifiée après une future publication autorisée. Linux/macOS non qualifiés.
Voir [rapport](../../../Docs/ODG-VECTORCORE-PERF-2S-INTEGRATION-001.md).
Les sections suivantes sont historiques, conservées intégralement.

---

# PERF001 — adoption locale ODG-VECTORCORE-PERF-ADOPTION-002

Le package courant est `feed/OpenDark.VectorCore.0.1.0-perf001.1.nupkg`.
Il est ajouté aux sources de travail destinées à la prochaine consolidation Git ;
aucun commit/push de ce lot n'est autorisé. QP5B ci-dessous reste intact comme
référence historique. Après publication de la consolidation, le feed relatif
sera récupérable par clone sur Windows, Linux et macOS sans transfert manuel.

SHA-256 nupkg : `6338ee2e08f02ffe38fb2c294c2439a4cff72eb933af920636745701af5db743`.
SHA-256 DLL : `b4bc275c2f53121dd04ede6e76311d8a6c68508b93f3f67051a0d8472d13dc64`.
Version informative :
`0.1.0-perf001.1+worktree.ddb9aa9ef64351e455078c40a98cac390343ca81a2906b6cf641ff6d155c4fee`.

Le manifeste embarqué historique garde `candidate=true` et `sourceCommit=null`.
Les mêmes sources runtime et recettes sont publiées séparément dans
[VectorCore au commit 3b7bff5](https://github.com/LeSireDeGrave/OpenDark.VectorCore/commit/3b7bff59037b10a6e695e4d1ba16cbfbe7686e5f).
Les 56 fichiers et la reproduction exacte de la DLL sont vérifiés dans
[le rapport d'adoption](../../../Docs/ODG-VECTORCORE-PERF-ADOPTION-002.md).
Aucun package ni métadonnée historique n'est réécrit.

SDK .NET 10 requis. Depuis la racine, sur chaque OS :
`dotnet restore OpenDarkGrave.csproj --configfile NuGet.config`, puis
`dotnet build OpenDarkGrave.csproj -c Release --no-restore`.
package.props impose les empreintes du nupkg, de la DLL restaurée et de sortie.
Le bootstrap accepte uniquement le profil exact de package.json et refuse les
collisions ; les scripts qualify-multios*.py et multios-public.json décrivent
la qualification historique QP5B, pas une recette PERF001 actuelle.
Historique reste le défaut ; Advanced doit être choisi explicitement. VC-006B
reste inactif. Recettes natives Linux/macOS non exécutées dans ce lot Windows.

---

# QP5B — livraison autonome depuis le dépôt privé ODG (historique)

Depuis ODG-VECTORCORE-DELIVERY-001, le package exact
`feed/OpenDark.VectorCore.0.1.0-qp5b.1.nupkg` est versionné dans ce dépôt privé.
Un clone suffit : aucun transfert manuel ni bootstrap depuis Windows nécessaire.
NuGet.config conserve le feed relatif et les autres sources ; package.props
vérifie les empreintes du nupkg, de la DLL restaurée et de la DLL construite.

SHA-256 nupkg : `cdd5a240a87b7ee9ca6db32154d3baa0d902258b0f068b1c0b5be959eaf35400`.
SHA-256 DLL : `07d18bcaa900f43141df3b814e6e684fc395bdc9f42446e109c1e93d7d889c57`.

SDK .NET 10 requis. Depuis la racine :
`dotnet build OpenDarkGrave.csproj -c Release --configfile NuGet.config`.
Les autres dépendances publiques demandent un accès NuGet ou un cache complet.
[Restauration isolée et reprise Windows/Linux/macOS](../../../Docs/ODG-VECTORCORE-DELIVERY-001.md).
Moteur historique par défaut ; VC-006B non autorisé. Le package n'est ni
reconstruit ni modifié, avec ses sources et mentions légales intactes.

Les paragraphes ci-dessous sont historiques : leur exigence de réception
séparée du nupkg est remplacée par cette livraison.

---

# QP6 - current experimental package

OpenDark.VectorCore 0.1.0-qp5b.1 is pinned in Tools/VectorCore/package.json and package.props.
Receive the authorized nupkg with bootstrap-feed.py; the previous vc003f.1 nupkg remains intact.
The default engine is historical. Process-only profiles QP6.Mini.Exact / QP6.Mini.Advanced
are restricted to the qualified original mini sRGB pixels. See Docs/RECETTE-VC-006A-QP6.md
and Docs/ODG-ODV-VECTOR-CORE-VC-006A-QP6.md for options, receipts, limits and rollback.
No global activation or VC-006B authorization. GPL license and notices unchanged.

Previous historical documentation follows verbatim.

---

# VectorCore — raccordement expérimental VC-005A

Package GPL-3.0-or-later exact 0.1.0-vc003f.1, sources correspondantes embarquées. Identité, commit source, hashes et dépendances dans Tools/VectorCore/package.json ; LICENSE/NOTICE extraits sans changement du nupkg autorisé. Aucun composant Skia/Avalonia/ODG/Cricut ni SDK dans ce runtime BCL.

Depuis ODG : `python -B Tools/VectorCore/bootstrap-feed.py <nupkg-autorisé>`. La réception vérifie package, licence, commit et DLL avant copie et refuse toute collision. Le feed local relatif est autonome ; aucune référence permanente vers le dépôt de développement VectorCore. Le nupkg et les caches sont ignorés par Git. Une nouvelle machine doit recevoir ce même package et vérifier son SHA, sans registre public.

Seul Services/VectorCoreVectorizationAdapter.cs appelle ce package, hors commandes utilisateurs. Aucune activation d'interface ou remplacement historique dans VC-005A. Le reçu demeure attaché à son graphe raster Core et ne certifie pas un Path ODG édité. Le passage ultérieur aux commandes requiert VC-005B et une autorisation distincte.
