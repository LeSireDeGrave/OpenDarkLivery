# ODL-V1.0.2-AUTONOMIE-FINALE-001

28 décembre 2026 · Windows 11 x64, build 26300 · Branche locale `release/v1.0.2`

**Installée pour recette utilisateur.** La V1.0.1 reste la référence stable. Aucun commit, push, tag ni changement sur GitHub. Aucun simulateur lancé.

## Corrections FIX3 et FIX4

- Le filtre de distribution omettait DirectXTex. Le repli sur le dossier de développement masquait le défaut. La compilation et le conditionnement incluent maintenant le [texconv Microsoft de mai 2026](https://github.com/microsoft/DirectXTex/releases/tag/may2026) et sa [licence MIT](https://github.com/microsoft/DirectXTex/blob/may2026/LICENSE). La conversion vérifie l’empreinte du seul EXE livré. Formats et paramètres DDS conservés.
- Les fichiers PMR importés et les caches PSD, XCF et GIMP utilisent le profil. Le contrôle des fichiers dérivés PSD et GIMP permet leur reconstruction depuis les originaux. Les associations existantes sont conservées. Les anciens dossiers de développement ne sont plus explorés par défaut. Pour réutiliser un ancien gabarit externe, importer son original depuis Ressources.
- L’assistant combine installations Steam, racines personnalisées, dossiers connus et bibliothèque UV. Il distingue les candidats repérés de la lecture effective du guide sélectionné. Les commandes orientent vers les sources, l’import et l’association. Les instructions propres à chaque jeu, le manuel et l’aide PMR ont été actualisés. iRacing est indiqué comme suspendu. Les six guides « Comment créer ma livrée ? » restent accessibles.
- Les raccourcis locaux héritaient de l’ancienne icône. L’EXE, la fenêtre et les deux liens utilisent désormais l’icône officielle de la version. Le moteur de composition, les codecs, les formats de projet et les mécanismes de sauvegarde restent inchangés.

## Quatre parcours vérifiés techniquement

1. **Autonomie.** Démarrage depuis l’installation temporaire hors dépôt, profil neuf, PATH réduit et dossiers temporaires isolés. Accueil, configuration, détection, inventaire, aide et glossaire ouverts à 96 PPP. Sortie normale. Le PC conserve ses jeux, son registre Steam et ses prérequis. Aucune certification sur un Windows vierge distinct ni trace exhaustive des accès système.
2. **PMR.** Import dans le profil témoin du guide GIANTS 2.4 de la Porsche 911 GT3 Cup (992), identité et contenu comparés au projet repère. L’assistant passe de 0 à 1/4 et valide la lecture à 4096 × 4096. Création d’un nouveau ZIP depuis la copie du projet décoré avec le convertisseur installé. Relecture ODL et CRC des six entrées réussis, carrosserie BC7 4096 × 4096, ARM BC7 2048 × 2048, miniature BC7 2048 × 1024, icône DXT1 512 × 512. Aucun temporaire PMR résiduel. Import du ZIP AusV8 par empreinte et contrôle des prérequis Ford réussis. BMW, Ford et Holden restent à tester pour l’export dans ce lot.
3. **Préservation.** Copie McLaren 720S LMGT3 EVO sauvegardée et rouverte. Comparaison identique des 9 calques, 48 objets, 43 ressources et données de livrée, perspective incluse. Export et relecture des deux TGA LMU à 4096 × 4096. Les 16 777 216 pixels RVB de la carte de régions correspondent à la ressource d’origine. Les preuves A01 à A12 restent limitées aux parties inchangées du [registre](REGISTRE-FONCTIONNEL.md). Aucun nouvel essai DDS AMS2 ni test NTFS sensible à la casse.
4. **Distribution.** 1 491 fichiers applicatifs, 1 652 empreintes du manifeste vérifiées après installation. Les deux liens utilisent le profil isolé et l’ICO installé. Désinstallation réussie, retrait des 1 651 fichiers intacts du manifeste, conservation du projet, de la notice modifiée et des six fichiers du profil. Les deux liens précédents ont été restaurés à l’identique.

## Ressources sur profil vierge

| Simulateur | Références avec fichier identifié avant import | Suite du parcours |
|---|---:|---|
| Le Mans Ultimate | 35/35 | Gabarits du jeu, paire TGA vérifiée sur McLaren |
| Automobilista 2 | 0/265 | Reiza, extraction manuelle ou PNG selon le modèle, profil XML et emplacement à confirmer |
| Assetto Corsa 2014 | 147/297 | SDK et dossiers des véhicules, compléments auprès du créateur du mod |
| Assetto Corsa EVO | 0/73 | Dossiers Kunos séparés, sauvegarde du garage et finition à vérifier |
| Assetto Corsa Rally | 20/20 | Gabarits identifiés dans le jeu |
| Project Motor Racing | 0/4 | [GIANTS](https://gdn.giants-software.com/downloads.php) et [Straight4](https://projectmotorracing.com/mod.php?mod_id=355193), Porsche vérifiée après import |
| **Total** | **202/694** | **Six installations détectées** |

Ce décompte concerne les références, sans dédoublonnage des véhicules physiques. Les 492 autres références restent sans fichier reconnu sur ce profil. Les ressources personnelles et celles des jeux ne sont pas redistribuées. Les 67 correspondances EVO antérieures sont conservées sans requalification individuelle. Aucun élément probant supplémentaire pour 240Z Tuned, AE86 Tuned, Supra V2 Drift, Ferrari F2004, Ferrari SF-25 et Mercedes-AMG GT2. Le lien du guide Google Kunos n’a pas pu être vérifié en ligne. Les téléchargements, les installations en jeu et le rendu en piste restent non vérifiés.

## Distribution et installation

Une compilation Release avec restauration verrouillée, **0 erreur, 0 avertissement**. Une génération Inno Setup x64 réussie. Prérequis de l’installateur disponibles sur le poste, .NET 10 x64 et WebView2. GIMP 3 reste nécessaire pour certains traitements externes. Le lecteur RAR dépend des outils disponibles.

`OpenDarkLivery-Setup-v1.0.2-win-x64.exe` · **72 900 987 octets**, sans signature ajoutée.

SHA-256 `d30e1a45e7e25c5994749027d9f221767f378bb87d5144ac6d539136a8c79c6c`

Le dossier local `artifacts/release-v1.0.2/dist` contient les sources ODL, les sources tierces, les licences, les notices, le manuel, les notes FR/EN et les 13 empreintes vérifiées. Les 60 archives tierces référencées sont identiques aux preuves V1.0.1. Le manifeste comprend 68 composants. Version de texconv 2026.5.8.1 et empreinte conformes à Microsoft, licence identique. Aucun blocage de redistribution identifié dans les changements examinés. Cette vérification documentaire ne vaut pas avis juridique général.

Sur le PC Gaming, le Bureau et le menu Démarrer ciblent `E:\OpenDarkLivery\Installations\1.0.2\Versions\1.0.2\OpenDarkLivery.Candidate.exe`. Le profil habituel reste en place. Empreintes du catalogue d’associations et des index UV et Studio inchangées. Les exemples privés du Studio ont été repris uniquement sur ce PC après contrôle des fichiers distribués. La nouvelle jonction rejoint les 777 dossiers existants. Aucun modèle personnel testé. Le secours `1.0.1-rc.3` conserve la DLL de la V1.0.1 publiée. L’ancien lien Bureau vers FIX2 est sauvegardé par Inno. Aucune version antérieure supprimée.

**À valider par le propriétaire.** Ergonomie et parcours sur le profil habituel. Défaut mineur observé au singulier dans le compteur « 1 gabarits UV ». Aucun blocage technique constaté sur les quatre parcours. Publication en attente d’un GO distinct.
