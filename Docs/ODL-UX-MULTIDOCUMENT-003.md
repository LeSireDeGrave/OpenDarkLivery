# Qualification des ateliers 2D et de l’accueil permanent

15 décembre 2026 · ODL-UX-CANEVA-COMPACT-001 · ODL-UX-ATELIER-CLOSE-001 · ODL-UX-MULTIDOCUMENT-003

## Périmètre

La candidate de recette reste isolée de l’installation Bureau. Empreinte SHA-256 de `OpenDarkLivery.Candidate.dll` vérifiée avant le lancement du banc et après les essais.

`C754DF81A2F1E577F2FD3FCBE59ADAA18110C1FCB886A1CBC7DF09286D93D8CA`

Les preuves sont dans `E:\OpenDarkLivery\Development\qualification\ODL-UX-MULTIDOCUMENT-003`. Les chemins ci-dessous sont relatifs à ce dossier. Le banc [WorkshopChecks.cs](../Qualification/V1-2D/Multidocument/WorkshopChecks.cs) utilise un profil indépendant, une copie de la Porsche Q1 Endurance et des designs libres de test.

## Comportement observé

- Les quatre commandes UV d’origine restent dans leur hôte avec des cibles de 36 × 36 unités logiques. La barre partage la ligne des onglets. Lorsque le canevas mesure moins de 550 unités, cette ligne occupe toute la largeur de l’atelier. Sur une fenêtre de 640 unités, la zone de défilement mesure 320 unités avec un document ouvert.
- Les contrôles à 1, 2, 5, 10, 20 et 50 ateliers vérifient la mise en visibilité du dernier onglet. À dix ateliers, la molette déplace la bande, la flèche gauche la ramène au début et les commandes de navigation bouclent dans les deux sens. La liste compte 50 entrées et la recherche « libre 27 » active le document attendu.
- Le retour à l’accueil puis à l’UV conserve la caméra à 157 %, la sélection, le calque ajouté, l’état modifié et l’historique d’annulation. Le canevas inactif est masqué, son minuteur de miniature est arrêté et ses caches de pixels recréables peuvent être libérés.
- L’annulation conserve l’atelier UV. Après abandon explicite des changements, l’accueil revient. La tentative de sauvegarde vers un dossier nommé `collision.odl` produit le refus attendu consigné dans `series/final.log`. Le design modifié reste ouvert. Une nouvelle sauvegarde vers un fichier valide réussit et la réouverture restitue son calque.
- Les vingt cycles exercent la liaison Ctrl+W, la croix, le menu et la commande de la barre d’état. L’accueil reste visible sans onglet fictif. La création rapide peut être annulée. La dernière fermeture d’une copie UV enregistrée revient aussi à l’accueil.

## Mémoire du processus en Mio

| Étape | Tas managé | Mémoire privée | Ensemble de travail |
|---|---:|---:|---:|
| 1 atelier UV | 223 | 1 218 | 968 |
| 2 ateliers | 129 | 1 142 | 883 |
| 5 ateliers | 224 | 1 085 | 849 |
| 10 ateliers | 372 | 999 | 787 |
| 20 ateliers | 688 | 1 491 | 1 318 |
| 50 ateliers | 1 628 | 2 361 | 2 163 |
| Cycle 1 | 92 | 1 728 | 1 704 |
| Cycle 5 | 91 | 1 386 | 1 344 |
| Cycle 10 | 91 | 929 | 895 |
| Cycle 15 | 91 | 720 | 688 |
| Cycle 20 | 91 | 713 | 680 |

Les paliers d’ouverture sont des relevés ponctuels sans collecte imposée. Après la fermeture du lot, les contrôles forcent une collecte aux cycles indiqués. Aucune des 49 fenêtres de design suivies par référence faible ne reste accessible au dernier contrôle. Le banc sépare la manipulation des fenêtres de la mesure pour éviter de les retenir par ses propres variables. Les 49 designs libres sont légers. Ce résultat ne prédit pas la consommation de 50 projets UV 4K.

## Captures et limites

Les PNG dans `series/final` sont des rendus Avalonia des contrôles de la fenêtre native de recette avec un HWND vérifié. Le poste était réglé à 100 %. Les facteurs 125 % et 150 % ont été appliqués à la rasterisation des captures. Le passage entre deux moniteurs de DPI physiques différents reste à vérifier. Les menus généraux déjà serrés à largeur minimale sont hors de la rangée modifiée.

| Capture | Contrôle |
|---|---|
| Sport.png | UV, mode Sport, 1 580 unités, 100 % |
| Light.png | UV, mode clair, 640 unités, 125 % |
| System.png | UV, mode système, 3 440 unités, 150 % |
| UV-10.png | Dix ateliers, 800 unités, commandes fixes |
| Design-50.png | Cinquantième atelier visible |
| Recherche.png | Contenu du menu filtré |
| Accueil.png | Retour après abandon explicite |
| Retour.png | Retour après fermeture de la dernière UV enregistrée |

## Non-régression et stockage

Les 568 scénarios généraux ont réussi, sans échec, scénario ignoré ni écart de liste avec la référence. Les 41 recettes conditionnelles de cet ensemble ont été rejouées avec leurs ressources dans 27 exécutions ciblées. Les 41 résultats sont conformes. Preuves dans `reference.trx`, `conditionnels.csv`, `applicables`, `conditions` et `SHA256.txt` (40 empreintes vérifiées). La compilation du produit est sans avertissement. Le banc de référence conserve l’avertissement CS9113 sur un paramètre inutilisé.

La [charte UX](CHARTE-UX.md) décrit le comportement approuvé. La galerie locale `series/final/Galerie.html` permet d’agrandir les huit captures. Le dossier de qualification sur E occupe 967 625 252 octets après nettoyage, dont 872 404 091 pour le banc isolé conservé pour arbitrage. Le retrait des fichiers de travail des recettes conditionnelles a libéré 2 189 399 995 octets. L’absence de relevé SSD initial empêche de donner une variation nette pour l’ensemble du poste.

Le raccourci Bureau cible toujours le lanceur existant `LocalData/Launch-OpenDarkLivery.exe`. Sa présence a été contrôlée sans relancer l’installation personnelle. Aucune promotion de la candidate, intervention sur Q2C, modification des six simulateurs, reprise 3D, création de commit ou publication.
