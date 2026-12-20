# ODL-PROJECT-001 — contrat V1 et pré-mortem

Contrat établi avant modification du modèle, 19 novembre 2026. Baseline ODL :
main, b56ca7565f50578bde55e32fed4c70f01f355213, bootstrap local non commité.
Les 233 désindexations préparées et tous les fichiers/proofs antérieurs sont
préservés. Aucun commit/push ni autre dépôt inclus dans le GO.

## Audit et décision

Document actuel : liste immuable ordonnée, GUID par objet, matrices affines,
texte éditable et octets d'image immuables. L'historique fournit déjà des points
de sauvegarde ; sélection et caméra sont transitoires. Les couleurs sont encore
des constantes du rendu, sans éditeur de style. Aucun flux Nouveau/Ouvrir/Save,
ni confirmation de fermeture. Aucun système de traduction disponible ; les
libellés français existants sont conservés, sans deuxième système de traduction.

ZIP/JSON est retenu : System.IO.Compression, System.Text.Json et SHA256 de .NET
10 suffisent. Pas de nouveau package ni changement de licence : GPL-3.0-or-later
et dépendances existantes, décodeur PNG/JPEG SkiaSharp déjà utilisé.

## Contenu

Archive .odl : `manifest.json`, `document.json`, `assets/<sha256>.png|jpg`.
JSON UTF-8, format `OpenDarkLivery`, schéma entier 1 ; identifiant documentaire
stable, empreinte du JSON documentaire. Objets ordonnés : GUID, type explicite,
dimensions, matrice (A B C D E F), texte, apparence (ARGB remplissage/trait,
largeur de trait, opacité), référence d'image éventuelle. Dimensions de page
persistées (800 × 500 mm par défaut). Identité préservée par Enregistrer sous.

L'apparence devient une propriété minimale du modèle pour conserver les couleurs
et l'alpha ; aucun nouvel éditeur de style n'est ajouté. Les valeurs initiales
reprennent exactement le rendu du bootstrap. Les assets sont intégrés tels quels,
sans réencodage ni chemin source, dédupliqués par SHA-256 et partagés en mémoire
à la réouverture. Les images inutilisées ne sont pas écrites.

Non persistés : sélection, caméra, pile Undo/Redo et chemins locaux. Après
ouverture validée : nouvelle instance documentaire, sélection vide, historique
vide propre. Une sauvegarde marque l'état capturé ; une mutation concurrente
reste sale et un Undo revenant à cet état peut redevenir propre. Aucun domaine
jeu/voiture/template/UV ou format ODG.

## Validation et limites

Signature ZIP ; entrées uniques et noms stricts (aucune extraction disque), pas
de symlink, dossier, chemin absolu, traversée ou entrée étrangère. Maximum 130
entrées, archive 70 Mio, manifeste 16 Kio, JSON documentaire 4 Mio, assets 64 Mio
au total et 16 Mio chacun, 16 millions de pixels uniques au total, 10 000 objets.
GUID non vides/uniques, nombres finis et bornés, matrices inversibles, style
valide, types/versions/champs inconnus et propriétés JSON dupliquées refusés.
Toutes les références, empreintes et dimensions d'image sont vérifiées ; décodage
complet avant remplacement du document. Une lecture échouée ne touche ni le
document, ni l'historique, ni son état sale.

## Transaction de fichier et UI

Instantané immuable pris côté UI, travail ZIP/validation/E/S en arrière-plan.
Progression visible et commandes d'édition désactivées pendant l'opération.
Ouverture : lire/valider tout avant de proposer le remplacement d'un document
sale. Nouveau, Ouvrir et Fermer proposent Enregistrer / Abandonner / Annuler ;
abandon seulement sur choix explicite. Enregistrer sous confirme un écrasement.
Un fichier modifié extérieurement depuis l'ouverture/sauvegarde est refusé par
comparaison d'empreinte, au lieu d'être écrasé silencieusement.

Temporaire créé exclusivement dans le dossier cible, archive vérifiée puis
Flush(true). Nouvelle destination : Move sans écrasement. Destination existante :
Replace avec sauvegarde de secours unique, sans repli suppression-destination.
Le fichier final est contrôlé avant succès. Une erreur conserve les fichiers
de récupération existants et l'état sale ; leurs chemins sont signalés. Après
succès confirmé seulement, le backup créé par cette transaction peut être retiré
(un problème de retrait devient une réserve visible, pas une fausse erreur de
sauvegarde). Aucune ancienne copie de secours de l'utilisateur n'est écrasée.
L'empreinte du backup est également comparée à celle attendue : une modification
concurrente détectée à cette frontière provoque un conflit signalé et conserve
la copie remplacée, même si le fichier final a déjà été écrit. Le document reste
alors modifié en mémoire. Une ouverture après confirmation Enregistrer relit le
candidat si cette confirmation a changé le fichier choisi.

Les API ne prouvent pas une atomicité/durabilité universelle : File.Replace
dépend du FS/OS, un écrivain externe peut intervenir entre contrôle et remplacement,
et aucun fsync portable du répertoire n'est promis. Le backup protège la version
effectivement remplacée en cas d'erreur ; pas de rollback aveugle sur une destination
qu'un autre processus pourrait avoir modifiée. FS non compatible : refus explicite.
Références primaires : [File.Replace](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.replace?view=net-10.0),
[FileStream.Flush](https://learn.microsoft.com/en-us/dotnet/api/system.io.filestream.flush?view=net-10.0).

## Pré-mortem et STOP

| Risque | Prévention | STOP |
|---|---|---|
| Écrasement/perte | Temporaire vérifié, sauvegarde de secours, empreinte externe, confirmation explicite | Ancien valide perdu ou remplacement partiel du document |
| ZIP malveillant / mémoire | Noms exacts, tailles/nombre bornés, validations avant publication | Budget contournable ou contenu exécuté |
| Perte image/style/identité | Assets incorporés, partagés, styles explicites, comparaisons round-trip | Perte silencieuse ou type non représenté accepté |
| Undo/savepoint incorrect | État de sauvegarde identifié et pile vidée seulement à l'ouverture | Document déclaré propre à tort |
| UI bloquée ou fermeture intempestive | Travail asynchrone, état occupé visible, choix annulation | Remplacement sans accord ou exception non gérée |
| Preuves/binaries actifs | Build du lot isolé sous artifacts/project-001, cache NuGet partagé | Tentative d'écraser l'ancien Release utilisé par 30952 |
| Portabilité | BCL + Avalonia StorageProvider, aucun chemin privé sérialisé | Ne pas déclarer un OS testé sans exécution réelle |

Qualification bornée : tests de persistance et flux UI de fichier, neuf tests
bootstrap, build Release et diff. Fixtures synthétiques dans un seul dossier
ignoré. Aucune suite complète, instance hors sandbox, modification d'index ou
suppression de preuves sans GO distinct. Linux/macOS et recette native du nouveau
lot restent à qualifier si inaccessibles. Rapport puis STOP.
