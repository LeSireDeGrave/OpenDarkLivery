# Release 2D consolidée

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

## Qualification sous Windows

Le dossier de preuves est `ODL-2D-CONSOLIDATION-001`. Les chemins du tableau sont relatifs à ce dossier.

| Contrôle | Observation | Preuve |
|---|---|---|
| V6 et fidélité | Vingt cycles sur chacune des copies Peugeot 306 Maxi, Oreca 07 et Porsche Q1, avec modification, sauvegarde, réouverture et comparaison du rendu | `memoire/Peugeot.log`, `Oreca.log`, `Porsche.log` |
| Contrôles graphiques | 42 contrôles réussis, avec exports et portées de rendu | `Q1-final/tests.log` |
| Matériaux ACR | 20 véhicules exercés, avec export, réception, transparence BC3, traitement des personnalisations et installation/restauration isolée | `vitrages/tests.log` |
| Atelier UV et design libre | 1 à 50 ateliers, trois thèmes, recherche, caméra et sélection conservées, 20 cycles de fermeture, sauvegarde refusée puis réussie, retour à l’accueil | `series/consolidee.log` et captures dans `series/consolidee` |
| DPI | Déplacement de la fenêtre UV entre deux écrans de densités différentes et restauration des réglages. | Journaux de qualification |
| Référence 2D | 568 scénarios généraux réussis. Les 41 recettes conditionnelles ont ensuite été exercées avec leurs ressources, toutes réussies et rapprochées de leurs identifiants | `definitive.trx`, `conditionnels.csv` |
| Six simulateurs | Les recettes applicatives exercent les parcours pris en charge pour AMS2, LMU, PMR, AC, EVO et ACR. Les verdicts de rendu en jeu restent ceux des recettes visuelles antérieures | TRX et journaux dans `applicables` et `conditions` |

La première sonde graphique précompilée faisait référence aux signatures multipilotes de Q2B. Le banc Q1 a été recompilé contre la consolidation avec vérification de son MVID. Un premier rejeu a rencontré une collision avec un fichier AI laissé par l’essai précédent. Les 42 résultats finaux proviennent d’un dossier vierge. Les journaux de diagnostic sont conservés.
