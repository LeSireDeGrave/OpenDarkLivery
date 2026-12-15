# Release 2D consolidée proposée au propriétaire

**Version 1.0.0-consolidation2d001** · Windows x64 · 15 décembre 2026.

| Identité | Valeur |
|---|---|
| Base Git | `8f34347f966543cac7d76efef3367811aaae2e45` |
| Checkpoint Q2 et Q2B conservé | `4efd8eb6543e029fbe4917a239a5760bbca57a74` |
| SHA-256 de la DLL | `169302545608A355F11BD34CDCB2BB58B0C7C21FDE4187BD3D3CC193F0AD3B89` |
| MVID | `2111eee775ef45ff8d50c2c9ec2e8a1d` |

## Contenu et dépendances

La sauvegarde mémoire modifie la capture V6, les blocs raster, l’archive transactionnelle, la récupération et le nettoyage des caches. La fermeture d’un document utilise le même service de sauvegarde. Les onglets conservent les ateliers et libèrent les caches graphiques recréables. Le correctif ACR associe les vitrages aux ressources du véhicule dans les parcours de génération, de réception et d’installation.

Le report a utilisé le parent des développements multipilotes. Dans les fichiers communs aux deux branches, seuls les changements postérieurs au checkpoint Q2B nécessaires aux cinq lots ont été reportés. Le fichier de projet identifie la nouvelle version. Le paquet produit contient les mêmes 102 chemins que la Release installée, selon la méthode de sélection du lanceur Bureau. Les 18 observations Q2C restent ouvertes dans leur registre.

## Qualification sur PC-GAMING

Le dossier de preuves est `E:\OpenDarkLivery\Development\qualification\ODL-2D-CONSOLIDATION-001`. Les chemins du tableau sont relatifs à ce dossier.

| Contrôle | Observation | Preuve |
|---|---|---|
| V6 et fidélité | Vingt cycles sur chacune des copies Peugeot 306 Maxi, Oreca 07 PX et Porsche Q1, avec modification, sauvegarde, réouverture et comparaison du rendu | `memoire/Peugeot.log`, `Oreca.log`, `Porsche.log` |
| Contrôles graphiques | 42 contrôles réussis, avec exports et portées de rendu | `Q1-final/tests.log` |
| Matériaux ACR | 20 véhicules exercés, avec export, réception, transparence BC3, traitement des personnalisations et installation/restauration isolée | `vitrages/tests.log` |
| Atelier UV et design libre | 1 à 50 ateliers, trois thèmes, recherche, caméra et sélection conservées, 20 cycles de fermeture, sauvegarde refusée puis réussie, retour à l’accueil | `series/consolidee.log` et captures dans `series/consolidee` |
| DPI réels | Fenêtre UV déplacée entre les moniteurs 1920 × 1080 à 120 DPI et 3440 × 1440 à 96 DPI. La relecture après restauration donne 96 DPI sur chacun | `dpi/passage125.log`, `dpi/restauration100.log`, `dpi/profil-passage125/UV-120.png` et `UV-96.png` |
| Référence 2D | 568 scénarios généraux réussis. Les 41 recettes conditionnelles ont ensuite été exercées avec leurs ressources, toutes réussies et rapprochées de leurs identifiants | `definitive.trx`, `conditionnels.csv` |
| Six simulateurs | Les recettes applicatives exercent les parcours pris en charge pour AMS2, LMU, PMR, AC, EVO et ACR. Les verdicts de rendu en jeu restent ceux des recettes visuelles antérieures | TRX et journaux dans `applicables` et `conditions` |

La première sonde graphique précompilée faisait référence aux signatures multipilotes de Q2B. Le banc Q1 a été recompilé contre la consolidation avec vérification de son MVID. Un premier rejeu a rencontré une collision avec un fichier AI laissé par l’essai précédent. Les 42 résultats finaux proviennent d’un dossier vierge. Les journaux de diagnostic sont conservés.

## Conservation et bascule après accord

Le fichier `conservation.patch` du dossier de preuves rassemble les corrections, les sources de qualification et les documents à enregistrer. Une application à l’arbre Git du parent dans un dépôt de vérification temporaire a confirmé les 25 contenus de production, comparés aux sources de compilation après normalisation des fins de ligne.

Le manifeste `promotion.csv` indique l’empreinte installée et celle attendue après bascule pour chacun des 102 chemins. Les 102 empreintes installées concordent avec la colonne Candidate du manifeste de la Release des clones. Sept fichiers changent, dont l’exécutable, la DLL du produit, le fichier deps.json et quatre dépendances. Les originaux correspondants sont conservés sous `retour`. La simulation a contrôlé les 102 fichiers après remplacement puis les 102 fichiers après restauration. Preuve dans `retour.log`.

Après accord du propriétaire, appliquer le patch local au parent identifié, enregistrer le commit sur une branche locale dédiée et contrôler son contenu. Pour la promotion, fermer ODL après sécurisation du travail ouvert, revérifier les empreintes installées, copier les sept fichiers identifiés du banc vers `E:\OpenDarkLivery\Development\bin\OpenDarkLivery.Candidate\Release\net10.0`, vérifier les 102 empreintes et lancer le raccourci Bureau. En cas d’échec, restaurer les sept originaux et comparer les 102 entrées à la colonne Installed.
