# AMS2 — Résolution du masque BC3 — consolidation002

Livraison locale du 23 décembre 2026 : **1.0.0-rc.2.consolidation002**. Aucun commit, push ni tag. Aucune écriture dans le jeu réel ni suppression de ressources personnelles.

## Cause et correction

Le préflight BC3 acceptait uniquement une peinture de base dont le masque était déjà confirmé. Les autres couvertures vérifiées du document n'étaient pas consultées. Le routage BC3 était réservé à la McLaren ; les autres profils refusaient un BODY BC3 au lieu de le traiter avec le moteur commun. Le témoin historique fonctionnait parce qu'il contenait une peinture à masque confirmé. Le gabarit McLaren officiel contient BACKGROUND et UV, sans masque natif de carrosserie : son alpha DDS ne peut pas être assimilé à un masque de peinture.

Le chemin commun reconnaît maintenant le format du BODY du slot pour les profils AMS2, y compris les profils construits depuis les associations natives. Les dimensions et niveaux sont ceux du BODY vérifié ; les dimensions doivent correspondre au profil ou à son atlas. La garde historique de la McLaren est conservée. L'original est retrouvé dans l'historique vérifié lorsqu'un export ODL est déjà installé, pour éviter de peindre sur un ancien export.

La résolution recherche la peinture confirmée, la couverture UV vérifiée, le masque technique incorporé, puis le calque Body Paint Mask du PSD associé, avec contrôle des empreintes, de l'identité du guide et des dimensions. Une association étrangère n'est pas réutilisée. Les protections sont exclues de la couverture ; une protection attendue mais inaccessible reste bloquante.

En l'absence de masque fiable, l'assistant affiche les zones proposées par le moteur UV existant et demande leur confirmation, ou permet l'import d'un masque PNG. La proposition est une aide à vérifier, pas une certification automatique de toutes les surfaces du véhicule. La couverture est enregistrée séparément de la peinture, dans le document ODL, avec historique. Il n'est pas nécessaire de refaire ou recolorer la livrée. Une nouvelle consultation reprend le masque associé. Le moteur BC3 conserve l'en-tête et les blocs alpha de tous les niveaux, ainsi que les couleurs hors couverture.

Composants : `BasePaint`, `RasterUvCoverage` existant, `Ams2Overrides`, `Automobilista2Profile`, préflight d'export, assistant AMS2 et association UV du document. Aucun nouveau moteur. Aucun profil d'un autre simulateur modifié. Le corps existant de l'association UV a été extrait dans une méthode commune sans changer son historique ni son stockage. Aucun report d'intégration AMS2 requis dans ODG ou ODV.

## Contrôles ciblés et limites

Inventaire de code : 46 profils AMS2 répertoriés, plus les profils dérivés ou résolus à partir de ressources natives. Le traitement suit le format de la ressource et ne dépend pas d'une liste de véhicules témoins. Cet inventaire ne démontre ni la présence d'un BODY BC3 pour chaque voiture, ni sa compatibilité en jeu.

- 8 cas automatisés exécutés sur les binaires définitifs : 8 réussites, 0 échec, 0 ignoré. Trois cas de profil avec ressources synthétiques ; récupération de couverture sans peinture de base, protection et identité du guide ; masques PNG ; refus de conversion BC3 vers BC1 ; conservation alpha et zones protégées sur chaîne de niveaux ; témoin McLaren historique avec export, aperçu, installation et restauration isolées.
- Un véhicule réel témoin : McLaren 720S GT3 Evo. Le test historique vérifie l'absence de différences d'alpha et de couleurs hors masque, puis la restauration des fichiers isolés. Résultats : `E:\OpenDarkLivery\Development\consolidation002\checks\ams2-release-final.trx` et sous-dossiers de recette.
- Contrôle graphique : ouverture d'une copie sans masque confirmé, installation AMS2, mode manuel, confirmation du masque, enregistrement sous un autre fichier et réouverture dans une instance vierge. Le dialogue reconnaît alors la couverture enregistrée. Aperçu contrôlé dans Sport et Clair ; fond neutre sombre pour rendre le guide blanc lisible. Preuves locales : `artifacts/fix10-ams2-bc3-confirmation-sport.png`, `artifacts/fix10-ams2-bc3-clair-final.png`, `artifacts/fix10-ams2-bc3-reouverture-final.png`.
- Projet de qualification : `E:\OpenDarkLivery\Development\consolidation002\qualification\McLaren-masque-confirme.odl`. Le témoin historique original est conservé.
- Aucun identifiant relevé en jeu n'a été inventé : le slot du témoin reste à confirmer pour le build réel actuel. Aucune installation réelle de livrée ni recette dans AMS2 exécutée. Autres véhicules, modèles personnels et simulateurs hors campagne ciblée ; aucune réussite en jeu n'en est déduite.
- Les DDS BC3 à en-tête DX10 restent détectés et refusés par le lecteur DXT5 existant ; ils ne sont pas convertis arbitrairement en BC1. La qualification porte sur BC3/DXT5 natif.

Deux défauts du montage initial des tests ont été corrigés : répertoire de résultats non configuré et protection placée dans le champ région du témoin synthétique. La série finale complète est verte. Deux compilations applicatives Release ont été nécessaires : le premier contrôle graphique a révélé le contraste insuffisant dans Clair. Une recompilation des seuls tests a également corrigé le montage du témoin. Il n'y a eu aucune installation intermédiaire ; cette itération est un écart à la demande d'une seule compilation.

## Installation et acquis conservés

Application : `E:\OpenDarkLivery\Installations\1.0.0-rc.2.consolidation002\Application`. SHA-256 de `OpenDarkLivery.Candidate.dll` : `71385EB7EE5A3537AEF6138230A40DB03B502FB1CB318AAD47BCCB1BB35CCA21`.

L'icône `C:\Users\frenc\Desktop\OpenDarkLivery.lnk` vise cette application avec le profil habituel `E:\OpenDarkLivery\Installations\1.0.0-rc.1\Profil`. L'ancienne installation et une copie du raccourci précédent sont conservées. Les binaires compilés ont été déplacés dans l'installation pour éviter un doublon ; le parc physique reste partagé par jonction vers `E:\OpenDarkLivery\StudioData\vehicles`.

Les 67 associations EVO sur 73, les six références manquantes documentées dans `ODL-V1-EVO-RESOURCES-001.md`, les sources officielles et les six logos restent dans les mêmes ressources et le même profil. Les preuves EVO et logos précédentes sont réutilisées, ces composants étant inchangés. Le catalogue moteur, le worker, les profils du parc et les matériaux distribués ont été comparés à consolidation001 : identiques.

Reçu : `E:\OpenDarkLivery\Installations\1.0.0-rc.2.consolidation002\ams2-bc3-receipt.json`. Aucune télémétrie ni collecte de temps supplémentaire activée. STOP pour recette utilisateur.
