# ODL-V1-DISTRIBUTION-001 — préparation bloquée

État au 26 décembre 2026 : **C — distribution bloquée par l’installation témoin**. Aucune publication, aucun commit, push ou tag. Zéro compilation applicative, zéro modification des moteurs. La version reste `1.0.0-rc.3.finalisation001`.

## Sources et licences

Le ZIP de référence possède l’empreinte attendue `22d81c460f8bda70c58aec0d6cd9fe03c3f3a9fbe7c718f9051fbb50c555bd6e`. Ses 1 492 fichiers applicatifs sont inchangés dans le matériel de conditionnement.

GLib du runtime Python est identifiée : **MSYS2 UCRT x64, 2.90.1-1**. La DLL correspond octet pour octet au paquet original local ; le PKGBUILD source correspond à son `.BUILDINFO`. L’archive officielle conserve les sources amont et les trois correctifs, dont les empreintes `.SRCINFO` ont été vérifiées. Cette correspondance résout la réserve de provenance GLib formulée dans FINALISATION-001.

Sources assemblées : ODL de travail avec ses modifications post-checkpoint, VectorCore du paquet qualifié et son manifeste, Avalonia.Skia à sa révision exacte, sources/recettes MSYS2 GPL/LGPL, Pillow/NumPy, Magick.Native et ses dépendances aux commits de la notice. Les fichiers PE de Pillow et NumPy concordent avec les wheels officiels après exclusion des seules données Authenticode, du checksum et du remplissage final. Les notices et copyrights originaux sont conservés. Une conformité juridique globale n’est pas déclarée ; la qualification de la distribution n’est pas achevée.

Archives préparées dans `artifacts/distribution001/dist` :

- `OpenDarkLivery-1.0.0-rc.3.finalisation001-Source.zip` : 9 738 595 octets ; SHA-256 `0b814d68c76c6a523a2b5b3d1d8bb7c0ffbc1ea99e47baf16d5ee0279e990f20`.
- `OpenDarkLivery-1.0.0-rc.3.finalisation001-ThirdPartySources.zip` : 627 425 305 octets ; SHA-256 `576ee2779de60d5d30c6cb5d6c5b6c5a889258e2efdf9d48389e787a47363f08`.

Les deux archives passent leur contrôle CRC. SOURCES.md explique la mise à disposition future côte à côte des sources et du binaire, sans frais supplémentaires ; le dépôt privé ne remplace pas cette fourniture. Aucun historique Git privé ni parc automobile n’est inclus.

## Installateur conservé comme preuve, non validé

Fichier : `artifacts/distribution001/dist/OpenDarkLivery-Setup-1.0.0-rc.3.finalisation001-win-x64.exe`.

Taille : **71 554 445 octets**. SHA-256 : `092f84b1c4ee94903180aa9f13da363d6d6e9cd7dc7aba26520a75cede1f83d1`.

Outil : Inno Setup **7.1.1**, distribution officielle dont la signature a été vérifiée. Le setup ODL est **non signé** ; aucun certificat de signature de code n’a été trouvé dans les magasins examinés. Aucun certificat ni contournement de protection n’a été ajouté. L’icône officielle existante est reprise.

## Trois contrôles : état réel

1. **Intégrité et sources :** les 1 492 empreintes correspondent au ZIP ; les archives sources sont lisibles et leur CRC est correct. Notices et preuves de provenance préparées. Pas de déclaration de conformité juridique exhaustive.
2. **Installation isolée : échec.** Assistant français, licence et logo observés ; .NET 10 x64 et WebView2 détectés. Le helper PowerShell retourne **1** pendant `ssPostInstall`, avant création du dossier `Versions`, du manifeste d’installation et des raccourcis témoins. Le diagnostic détaillé du processus enfant n’a pas été conservé par l’assistant : **la cause technique précise reste à établir**. La syntaxe des scripts et les prérequis locaux ne suffisent pas à expliquer cet échec. L’assistant a néanmoins permis d’atteindre sa fin ; son parcours d’échec et son journal doivent être corrigés avant une nouvelle qualification. Aucun lancement ODL témoin réussi n’est revendiqué.
3. **Désinstallation fonctionnelle : non réalisée**, car aucune application témoin n’a été installée. Les seuls fichiers de conditionnement et l’entrée Windows créés par la tentative ont été retirés explicitement après vérification de leur destination. Ce nettoyage ne vaut pas validation du désinstallateur. Le fichier personnel du profil témoin est conservé.

Les 741 empreintes de contrôle des trois versions protégées, des fichiers de profil sélectionnés, de `capture.py` et du raccourci officiel concordent avant/après ; la liste des installations et les 777 dossiers automobiles sont inchangés. Aucune nouvelle installation permanente. Les fichiers temporaires de conditionnement sont retirés ; le ZIP de référence, l’EXE non validé, les archives sources et les preuves sont conservés.

**STOP conformément à la consigne « En cas de blocage réel, documenter et STOP ».** Ne pas publier ni utiliser cet EXE comme installateur validé. La candidate installée sur le PC Gaming reste inchangée.
