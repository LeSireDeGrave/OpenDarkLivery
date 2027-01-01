# ODL-V1-DISTRIBUTION-001-FIX1 — génération arrêtée

État : **aucun nouvel EXE produit**. Une seule invocation d’ISCC effectuée, terminée avec le code **2**. Aucune nouvelle tentative. Zéro compilation applicative, zéro commande dotnet build/publish/restore/test, zéro publication.

## Cause initiale établie

Le journal initial identifie Inno Setup **32 bits**, malgré le mode d’installation 64 bits. Dans Inno 7, `Exec` vers `{sys}\WindowsPowerShell\v1.0\powershell.exe` depuis ce processus subit la redirection vers PowerShell 32 bits ; le mode d’installation ne change pas l’architecture du processus. Le helper emploie `$env:ProgramFiles` et interroge donc `C:\Program Files (x86)\dotnet`, où seul .NET **8.0.34** est installé.

L’événement PowerShell opérationnel **4100** de la tentative initiale confirme exactement : « Installez le runtime Microsoft .NET 10 x64 avant OpenDarkLivery. » Le runtime x64 **10.0.16** était bien présent et avait été détecté par le contrôle natif. Le code 1 provenait de ce second contrôle effectué dans le mauvais contexte. Les arguments et l’encodage n’étaient pas la cause.

Une reproduction directe dans un dossier de diagnostic a confirmé le fonctionnement du helper sous PowerShell 64 bits. Le point d’arrêt prévu avant copie n’a pas interrompu ce diagnostic ; le helper a effectivement créé une copie isolée et ses raccourcis isolés. Cette copie a été retirée. Ce diagnostic ne constitue pas un contrôle réussi du nouvel EXE.

Références : [architecture de Setup](https://jrsoftware.org/inno-setup/documentation/topic_setup_setuparchitecture.htm), [exécution et redirection sous Inno 7](https://jrsoftware.org/inno-setup/documentation/topic_isxfunc_exec.htm). Preuve locale : `artifacts/distribution001-fix1/initial-error.json`.

## Correction préparée

`Scripts/Distribution/OpenDarkLivery.iss` utilise explicitement `SetupArchitecture=x64`. La copie, les dossiers, les raccourcis, le lancement et l’enregistrement de désinstallation sont natifs ; aucun PowerShell n’est appelé. `Preparer-Inno.py` génère les entrées à partir des 1 492 fichiers Release vérifiés.

Les protections conservées dans le source sont : profil externe repris depuis le raccourci existant, dossier par version, refus d’écraser une version existante, sauvegarde/restauration des raccourcis, vérification du manifeste, suppression limitée aux fichiers inchangés et absence de parcours des jonctions. L’icône officielle, le français, l’éditeur et la version applicative sont conservés. Ces nouveaux parcours ne sont pas déclarés fonctionnellement validés.

## Blocage de l’unique génération

ISCC a rejeté le paramètre `Name` de `[Icons]` : `{code:GetDesktopBase}` ne contient aucun séparateur de chemin visible lors de son analyse, même si la fonction retourne un chemin complet. Le compilateur exige une déclaration de la forme `{code:GetDesktopDirectory}\OpenDarkLivery`. Le même défaut concernait le raccourci du menu Démarrer.

Les deux déclarations ont été corrigées dans le source après l’échec. **Aucune seconde génération**, même de vérification, n’a été lancée. Le source corrigé et son archive restent à générer et qualifier sous une nouvelle autorisation. Le lanceur PowerShell a également nécessité une correction syntaxique avant son premier appel effectif à ISCC ; cette erreur préalable n’avait démarré aucune génération.

## Licences et contrôles

Les sources tierces sont réutilisées à l’identique, sans nouvelles recherches GLib. Le manifeste public est complété avec **67 entrées de composants/paquets**, leurs versions, notices et preuves disponibles, ainsi que l’index des **60 archives sources tierces**. L’archive ODL reprend tous les sources applicatifs précédents ; seuls les fichiers de conditionnement et leurs instructions sont actualisés. La fourniture future prévoit les deux archives sources à côté de l’EXE, sans frais supplémentaires et avec un accès équivalent. Aucune certification juridique globale n’est revendiquée.

- Intégrité : **1 492 fichiers applicatifs identiques** au paquet de référence.
- Installation et lancement du nouvel EXE : **non réalisés**, faute d’EXE généré.
- Désinstallation du nouvel EXE : **non réalisée** ; le nettoyage de la copie de diagnostic ne la valide pas.
- Préservation : **741 empreintes de contrôle inchangées**, profil sélectionné, raccourci officiel et son icône, trois versions protégées, capture.py, liste des installations et **777 dossiers automobiles** conservés.

Dossier de préparation : `artifacts/distribution001-fix1/dist`. Les empreintes des archives et notices y figurent dans `SHA256SUMS.txt`. Nom prévu du nouvel EXE : `OpenDarkLivery-Setup-1.0.0-rc.3.finalisation001-win-x64.exe` ; **taille et SHA-256 sans objet puisqu’il n’existe pas**. L’ancien EXE non validé de DISTRIBUTION-001 est préservé dans son dossier d’origine. Aucun certificat ajouté, aucune signature revendiquée.

**STOP : l’unique génération autorisée est consommée.** Aucune installation officielle modifiée ; aucun commit, push, tag ou Release.
