# OpenDark.PluginSdk 1.0.0 — Plugin API 1.0

Contrats .NET 10 sans Avalonia, Core, exécutable ODG, laser ou licence PRO.
Dépendance documentaire : OpenDark.DocumentContracts 0.1.0, schéma 1 du lot 001.
Ces deux packages sont distribués ensemble par un feed NuGet local ; ne pas
substituer une autre version documentaire sans nouvelle qualification de l'hôte.

L'extension technique indépendante se trouve dans `Samples/PluginProbe` du dépôt
ODG. Elle référence uniquement le package SDK et ses dépendances transitives.
Elle n'est ni installée ni approuvée automatiquement par le produit.

Implémenter `IPlugin`, fournir une identité identique au manifeste puis enregistrer
les commandes et menus pendant `InitializeAsync`. Les inscriptions sont fermées
après initialisation et appartiennent au plugin : désactivation, erreur ou fermeture
retirent ses contributions du registre natif et révoquent ses accès documentaires.
Les palettes et fenêtres personnalisées, raccourcis réservables et API géométriques
supplémentaires ne font pas partie de cette V1.

Tous les callbacks s'exécutent sur workers : initialisation, CanExecute, commande
et Dispose. Les respecter comme potentiellement concurrents lors d'une annulation.
Coopérer avec les tokens. CanExecute reçoit un petit état immuable, pas le document ;
l'hôte garde sa réponse en cache, invalidée sur changement documentaire/sélection.
Une erreur de disponibilité désactive la commande jusqu'au prochain chargement.
Les libellés proposent un fallback et des traductions ; les icônes Path/Group
réutilisent les ressources de l'hôte, dans ses thèmes clair/sombre.

`Documents.CaptureAsync` marshal vers le propriétaire UI et renvoie les snapshots
immuables 001 ; l'analyse lourde peut rester sur worker. `InsertAsync` réutilise la
transaction 001 et n'est autorisé que pendant une commande vivante, avec capacité
déclarée. Une commande peut réussir **une seule insertion** ; elle peut recalculer
après un refus obsolète. L'initialisation et les nouvelles demandes des tâches
poursuivies après la fin d'une commande ne peuvent écrire. Toujours vérifier `TransactionResult.Applied` :
AppliedWithWarnings est déjà appliqué, il ne faut pas répéter l'opération.
Une erreur ultérieure de callback ne défait pas une insertion déjà validée :
elle reste une commande native unique, annulable par l'utilisateur.

Manifeste `plugin.json` (UTF-8, camelCase, schéma 1), exemple complet fourni dans
le sample : id lower-case à segments points/tirets, nom, version numérique X.Y.Z,
apiVersion `1.0`, nom de DLL adjacent sans chemin, classe d'entrée explicite,
capacités parmi `document.read`, `document.insert`, `commands`, `menu.creations`.
Les IDs des commandes commencent par `<pluginId>.`. Seul le menu Créations est
autorisé aujourd'hui. Aucun champ inconnu ou capacité future n'est accepté.

Installer chaque bundle dans `<dossier application>/Plugins/<pluginId>/`.
La découverte seule n'exécute rien. Une approbation locale explicite dans
`Plugins/approved-plugins.json` associe l'identifiant à l'empreinte SHA-256 de tous
les fichiers du bundle et à `enabled: true`. Le script `Tools/Plugins/approve.py`
calcule cette politique ; l'exécuter seulement après revue du code de confiance.
Passer `enabled` à false puis redémarrer pour désactiver durablement. Le produit
n'ajoute ni téléchargement, ni marketplace, ni gestionnaire communautaire.

Un ALC privé résout les dépendances managées adjacentes au bundle ; les assemblies
SDK/DocumentContracts et le framework sont partagés avec l'hôte. Les références
SDK/documentaires doivent correspondre aux versions d'assembly livrées par l'hôte.
Les dépendances privées natives et les chemins externes/liés ne sont pas supportés.
La désactivation retire les contributions ; les assemblies restent en mémoire
jusqu'à la fin du processus. Aucune promesse de déchargement à chaud.

**Confiance :** l'approbation locale exprime la décision de l'opérateur, pas une
signature de l'éditeur. AssemblyLoadContext n'est pas une sandbox. Une DLL approuvée
a les droits du processus. La limitation par contrat assure la cohérence de l'API,
pas une défense contre du code .NET malveillant ou un attaquant modifiant l'installation.
Les délais bornent l'attente de l'hôte ; ils ne tuent pas une tâche non coopérative.

Compatibilité initiale : manifeste 1 / API 1.0 uniquement. Toute rupture exige une
nouvelle version majeure ; aucune compatibilité future n'est présumée. Les diagnostics
de l'hôte indiquent ID + code (NotApproved, BundleChanged, IncompatibleApi,
InitializationFailed, CommandFailed…), sans exceptions brutes, chemins ou contenu.
Les instructions reproductibles de packaging et qualification se trouvent dans
`Docs/ODG-ODV-PLUGIN-API-002.md` du dépôt hôte.
