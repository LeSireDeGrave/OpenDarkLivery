# Distribution Windows x64 FIX2

L’installateur Inno Setup 7.1.1 utilise le mode natif x64. Le contrôle .NET 10 interroge le registre 64 bits et vérifie le runtime local. Les deux noms de raccourcis incluent explicitement leur dossier et leur nom de fichier. Le script ISS correspond à celui de l’archive de sources. Le conditionnement FIX2 réutilise la version interne 1.0.0-rc.3.finalisation001, validée par le propriétaire.

Une génération de l’EXE, aucune compilation applicative. L’installateur de 71 982 644 octets est sans signature numérique. Son SHA-256 est `f1e447aeebec3438da2133c6e1fd171993fb87b0aabcb6084e5d0809a3439f5b`.

- Intégrité. Les 1 492 fichiers applicatifs correspondent au manifeste du ZIP validé avant et après copie.
- Installation isolée. Les deux raccourcis pointent vers le profil témoin. La fenêtre OpenDarkLivery a répondu et le processus s’est fermé avec le code 0.
- Désinstallation isolée. Les 1 651 fichiers intacts ont été retirés. Le fichier modifié, le document personnel et les cinq fichiers du profil ont été préservés. Le raccourci précédent a été restauré.

Les archives ODL et tierces de FIX1 sont reprises à l’identique. Le manifeste relie les 67 entrées de composants aux notices et aux 60 archives tierces. Les sources et correctifs GLib MSYS2 UCRT x64 2.90.1-1 sont documentés dans SOURCES.md. La distribution réunit les sources, les instructions de reconstruction et les licences avec l’EXE. Voir les [notes de version](RELEASE-v1.0.0.md).
