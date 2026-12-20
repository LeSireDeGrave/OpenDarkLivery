# ODL V1 · Recette locale 002 du 20 décembre 2026

## Candidate consolidée · 1.0.0-rc.2.local004

Lancer [OpenDarkLivery-local004.lnk](../artifacts/V1-002/OpenDarkLivery-local004.lnk) dans le dossier `artifacts\V1-002`. Le raccourci utilise le profil local `candidate-state` et le paramètre `--no-desktop-extension`. Le raccourci du Bureau et le double-clic Windows sur les fichiers .odl restent associés à l’installation existante. Pour essayer plusieurs fichiers avec la candidate, les déposer ensemble sur [OpenDarkLivery.Document.exe](../artifacts/V1-002/bin/OpenDarkLivery.Candidate/Release/net10.0/OpenDarkLivery.Document.exe).

### Parcours de recette A et B

1. Ouvrir deux projets. Alterner les onglets, modifier une image, annuler la fermeture puis enregistrer. L’essai Windows vérifie un même cadre racine pour les deux éditeurs enfants, y compris au retour à l’accueil. Les dialogues et palettes flottantes restent indépendants. Le contrôle porte sur une instance et une ouverture groupée.
2. Placer les outils contextuels entre la zone de travail et les calques. Régler la séparation 3D et la largeur des panneaux. Passer par l’accueil puis redémarrer. Le banc a retrouvé la barre verticale interne à droite, la part de 47 % et la largeur de 428 unités. La fermeture avec plusieurs éditeurs a été corrigée et contrôlée jusqu’à la sortie du processus.
3. Dans [l’atelier Audi](../artifacts/V1-002/proof/atelier.png), activer le pot, importer une image, puis alterner Partagé, 2D et Partagé. Sur le même document, rotation libre, taille et déplacement ont été exercés à la souris avec annulation et rétablissement. Les saisies à proportions fixes et libres, le pivot, les angles de 90°, 180°, 270° et 23°, les deux miroirs, le transfert GPU et la relecture du fichier ont été contrôlés. Le verrou de proportions s’applique désormais aux dimensions saisies pour les images.
4. Ouvrir *Identité de la livrée*. Le nom reste distinct du titre du projet. Les parcours AC, EVO, Rally, LMU, PMR et AMS2 réutilisent cette information selon leurs contraintes. Une variante ou un paquet reçu peut conserver son propre nom. Les identifiants techniques restent ceux du jeu. La miniature personnelle reste une référence locale.
5. Vérifier le chemin avant installation. AC propose la création ou le choix d’une livrée existante. Sur les cibles liées à un projet ou à un emplacement du jeu, ODL déduit l’action de la destination. Le bouton ouvre le dossier ou son parent existant avant création. Les essais AC et Rally en dossiers isolés couvrent ajout, mise à jour et restauration. Le test AC vérifie aussi le refus d’un doublon, le nom accentué, l’équipe, le numéro et la préservation des métadonnées. Aucun transfert réel vers un simulateur.

### Mesures Audi Sport quattro S1 E2

Chaque série comprend cinq lancements distincts avec le même profil de preuve. Les médianes excluent le premier lancement de chaque série. [Les quinze mesures et les étapes](ODL-V1-002-Audi-local004.csv) incluent ces premières valeurs.

| Série | Démarrage médian | Sélection → atelier interactif | Plage à chaud de l’atelier |
|---|---:|---:|---:|
| local003 | 2 096 ms | 1 572 ms | 1 536–1 646 ms |
| local004 avant le dernier ajustement DPI | 1 821 ms | 1 457 ms | 1 441–1 493 ms |
| local004 finale via le raccourci | 1 871 ms | 1 489 ms | 1 468–1 512 ms |

Le recul ponctuel à 1 633 ms ne se reproduit pas en médiane. Le résultat final rejoint les 1,49 s de local002. Le démarrage à chaud dépasse encore 2 s une fois sur quatre dans la dernière série. La petite taille des séries ne permet pas d’attribuer les écarts à une modification précise.

La scène devient prête vers 1 294 ms, avec 108 ms pour le GLB et 143 ms pour l’éclairage. La préparation UV prend 66 ms. La composition et l’encodage prennent 102 et 273 ms en parallèle du chargement 3D. L’attente après envoi représente 149 ms, contrôle des pixels compris. Les durées se chevauchent. Les quinze mesures donnent la même empreinte RGBA pour 29 439 triangles et 2 048 × 2 048 pixels, avec zéro différence sur les 16 777 216 octets relus sur RTX 5070 sous Direct3D 11.

### Périmètre et réserves

Compilation Release x64 sans erreur ni avertissement. Deux tests de transaction réussis, avec un avertissement préexistant CS9113 dans le projet de tests. Les 276 tests antérieurs n’ont pas été relancés. [1920 × 1080](../artifacts/V1-002/proof/audi-1920-Sport.png) et [3440 × 1440](../artifacts/V1-002/proof/audi-3440-Light.png) ont été contrôlés dans les trois thèmes. En simulation 2560 × 1600 à 150 %, l’éditeur suit maintenant l’échelle du cadre, avec des largeurs logiques de 527 et 433 pour la 3D et les UV. Le changement physique à 150 %, le fichier Lancia d’origine et la vérification en jeu restent hors des preuves disponibles. Les acquis de local003, dont la bibliothèque 3D personnelle, sont conservés. La validation utilisateur précède tout remplacement de la Release.

SHA-256 de la DLL locale `54095488A14EC338C0F14CA0E066498358BA93A2760CA2DB4715FEDC0E816245`. L’empreinte de la DLL canonique reste conforme au [bilan rc.1](ODL-RC-1.0.0-rc.1.md).

## Historique · 1.0.0-rc.2.local003

La candidate de recette actuelle se trouve au chemin indiqué plus bas, dans le répertoire de travail isolé. Le binaire de la Release du Bureau et les associations Windows restent inchangés. La DLL locale porte l’empreinte SHA-256 `57434da58102dd975c45307554a9edfff3b4ef818615ee969164aa6f904ac23b`. Les mesures historiques de local002 sont conservées dans la section suivante.

**Essai libre.** Ouvrir *Modèles 3D → Importer un modèle 3D…*. Choisir un GLB ou glTF 2.0 autonome, avec ses ressources intégrées. ODL conserve un exemplaire dans le profil, reconnaît un nouvel import identique par son empreinte et ouvre l’atelier. L’aperçu conserve les matériaux du modèle. La décoration 2D se superpose aux surfaces munies du premier canal UV. Un modèle dépourvu d’UV reste observable et orientable. Les projections calibrées, l’export spécifique au jeu et l’installation ne sont pas déclarés compatibles sur cette seule base.

Sur la fiche, *Associer véhicule et gabarit…* permet de choisir le simulateur, l’identifiant du véhicule et un PNG carré, directement ou dans les gabarits référencés. L’association concerne les prochains ateliers. Les documents déjà créés gardent leur guide. La copie du maillage dans le profil reste nécessaire à la réouverture. [Bibliothèque personnelle](../artifacts/V1-002/proof003/bibliotheque-personnelle.png) et [atelier d’essai](../artifacts/V1-002/proof003/essai-libre.png). Sur cette capture, la grille turquoise est volontairement insérée comme image décorative pour tester le transfert des pixels translucides.

**Travaux de stabilisation et d’ergonomie**

- La fermeture de l’onglet actif garde la dernière image derrière le nouvel éditeur pendant deux rappels de rendu, avec une limite de 300 ms. Le lanceur a passé les essais d’annulation, d’abandon, d’enregistrement, de fermeture inactive et de retour à l’accueil. Les fenêtres natives restent distinctes.
- Seul l’adaptateur du jeu fournit les véhicules de son catalogue. Les modèles enrichissent les correspondances par identifiant exact. Les essais personnels sont séparés. Recherche, marque, provenance, catalogue, catégorie, état UV et favoris sont disponibles. La sélection 2D reste accessible. La vérification ACR donne zéro véhicule ajouté depuis les alias locaux.
- La [bibliothèque UV](../artifacts/V1-002/proof/gabarits.png) référence les guides connus, les fichiers et dossiers déposés ou choisis. Elle indexe les PNG, PSD et XCF, regroupe les empreintes identiques et conserve les favoris. Les dimensions et miniatures dépendent du décodeur. Le parcours des gabarits du jeu et la reprise des cartes techniques existantes restent disponibles.
- *Livrée → Associer à un véhicule…* prend une copie du design libre et préserve l’onglet original, même sans enregistrement préalable. La reprise conserve les positions si les grilles correspondent. La transformation historique à 80 % pouvait réduire un fond pleine page. Le témoin ivoire conserve ses pixels, ses dimensions et sa visibilité. Le fichier LanciaDeltaS4PX.odl reste introuvable. Son défaut précis reste à établir.
- La fiche d’identité versionnée du projet distingue nom de livrée, auteur, équipe, numéro, description, version et chemin de miniature. Assetto Corsa 2014 réutilise le nom, l’équipe et le numéro pour une nouvelle livrée. Une mise à jour conserve les métadonnées existantes. La destination et la commande d’ouverture du dossier utilisent le parcours d’installation existant.
- Les guides de symétrie indiquent la distance du centre à l’axe, le centre opposé et les écarts X/Y. Les livrées utilisent les pixels de l’atlas. Le magnétisme suit le réglage d’accrochage. Aucun clone n’est imposé.

**Qualification ciblée.** Compilation Release sans erreur ni avertissement. Tests natifs de l’import GLB, du glTF sans UV, de l’édition, de la persistance du modèle, de l’association, de l’archive ODL, des métadonnées AC en mémoire, des doublons et favoris UV, des deux axes et du retour au design initial. Une différence de transparence lors du premier essai a conduit au transfert RGBA sans perte pour les modèles personnels. Zéro octet différent sur les 16 777 216 octets GPU relus lors des contrôles finaux. Les séries antérieures n’ont pas été relancées.

| Mesure ponctuelle | Résultat |
|---|---:|
| Atelier du GLB personnel, premier démarrage dans un profil vierge, hors copie du fichier | 2 767 ms |
| Même modèle rouvert depuis sa fiche après redémarrage | 1 226 ms |
| Atelier Audi de référence | 1 633 ms |
| Relecture de l’index | 79 à 84 ms |
| Premier accès AC, puis ACR, AC et ACR | 691 / 46 / 35 / 27 ms |

Les contrôles ne couvrent pas encore une fenêtre native unique, les changements physiques de DPI à 150 %, la totalité des parcours de persistance, les fichiers glTF à dépendances externes, les atlas multiples, les gestes de glisser-déposer sur tous les formats, les installations réelles et la transposition de l’identité à chaque simulateur. La recette intégrale de A et B reste ouverte. Aucune campagne générale ni intervention en phase C.

## Historique · 1.0.0-rc.2.local002

**Windows x64, 1.0.0-rc.2.local002** sur `0f0965a8fac8b98487a2ebddce89fc61a0e1a79f` avec modifications locales. La phase A reste ouverte. Le raccourci Bureau et la Release `E:\OpenDarkLivery\Installations\1.0.0-rc.1\Application` sont conservés. Le binaire installé correspond à l’empreinte du [bilan rc.1](ODL-RC-1.0.0-rc.1.md). Sources utilisées dans `Preparation\ODG-Reprise`, références historiques vérifiées dans Git sans changement de branche.

Exécutable de recette sur cette machine

```text
C:\Dev\OpenDarkLivery\artifacts\V1-002\bin\OpenDarkLivery.Candidate\Release\net10.0\OpenDarkLivery.Candidate.exe
```

Le paramètre `--no-desktop-extension` reproduit le lancement du Bureau. Le profil local par défaut est `candidate-state`. Le lanceur `OpenDarkLivery.Document.exe` est à côté de la candidate. La recette utilise .NET 10, WebView2 et les ressources locales. La jonction `Parc-local\vehicles` pointe sur le parc existant de E: pour éviter de le dupliquer. Ne pas redistribuer ce répertoire comme paquet autonome. Aucune association Windows ni installation de simulateur modifiée.

## Temps mesurés

[32 relevés individuels et empreintes](ODL-V1-STABILISATION-GLOBALE-002.csv). Même machine et même parc. La référence est une compilation locale instrumentée avant optimisation avec la même résolution de la jonction WebView2. L’exécutable installé n’a pas été instrumenté. Quatre processus successifs par série, premier essai conservé dans le CSV et exclu de la médiane à chaud. Le tableau compare les séries de référence et de recette dans le même profil. Elles précèdent la dernière correction du dialogue de conversion V1.

| Mesure | Avant | Après | Gain |
|---|---:|---:|---:|
| Démarrage depuis Main, six essais chauds | 2 596 ms | 1 907 ms | 27 % |
| Sélection de l’Audi Sport quattro S1 E2 jusqu’à l’atelier utilisable | 2 191 ms | 1 491 ms | 32 % |
| Même parcours avec Formula K | 1 977 ms | 1 338 ms | 32 % |
| Audi, attente résiduelle après le signal de scène prête | 822 ms | 193 ms | 77 % |
| Formula K, même attente | 725 ms | 171 ms | 76 % |

**Contre-épreuve sur l’exécutable livré.** Les huit lignes `ControleFinal` proviennent du script dans un second profil, créé spécialement pour cet essai. Le premier accès prend 2 755 ms sur l’Audi et 1 942 ms sur Formula K. Les médianes à chaud sont respectivement de 1 564 ms et 1 361 ms. Le démarrage médian atteint 1 866 ms sur six essais chauds, avec un maximum de 2 014 ms. Même empreinte de texture et zéro octet différent sur les 32 ouvertures. L’empreinte SHA-256 de la DLL livrée vaut `e4c7648281b64ccf88de74883392cbe6fe8c40bde5df006a3e99666bf98a5897`.

Le chronomètre part du gestionnaire de sélection. Il s’arrête après validation du couple maillage–atlas, création du document et de l’éditeur, rendu de la scène, application de la texture, deux rappels d’animation du navigateur et retour à la file Avalonia. L’atelier doit être actif, visible, dimensionné, synchronisé et disponible. La recette relit aussi les pixels GPU puis vérifie la réponse de la caméra après la mesure. L’ouverture par le bouton de la bibliothèque filtrée a pris 1 304 ms lors d’un essai supplémentaire.

- L’ancienne séquence attendait la scène puis la temporisation de 175 ms avant de composer et encoder la première texture. Sur l’Audi, le début de composition passe de 1 594 à 499 ms après sélection. La composition et l’encodage prennent encore 100 et 268 ms, en parallèle de WebView2. Les éditions suivantes conservent leur temporisation.
- Lecture en flux des empreintes GLB et atlas. Décodage simultané de la base, du guide et de la protection sur les machines d’au moins quatre processeurs logiques, jusqu’à 2 048 px. Le reste conserve le décodage séquentiel en pleine définition. La préparation UV passe de 113 à 68 ms sur l’Audi et de 102 à 43 ms sur Formula K. Les sélections remplacées sont annulées.
- Le GLB et l’éclairage démarrent ensemble. Le temps propre au chargement GLB mesuré par le navigateur ne baisse pas sur ces modèles (111 à 113 ms et 72 à 226 ms). Il inclut l’attente de la boucle JavaScript. Le principal gain vient du chevauchement des opérations. Les temps des colonnes du CSV ne s’additionnent donc pas. Les colonnes éditeur, scène, début de composition et envoi indiquent des instants depuis la sélection.
- Le rendu WebGL existant sur RTX 5070 via ANGLE et Direct3D 11 a été conservé. Sur la même révision intermédiaire, l’Audi prend 1 477 ms sur GPU contre 4 516 ms avec SwiftShader logiciel. WARP a échoué sur un tampon de rendu incomplet. Aucun pilote forcé. Aucune simplification des maillages ni réduction de texture. Pour chaque série, mêmes empreintes par véhicule, 29 439 et 10 161 triangles de carrosserie respectivement, zéro différence sur les 16 777 216 octets RGBA relus par essai en 2 048 × 2 048.
- Au démarrage, réutilisation du profil de compilation .NET local. Un essai chaud sur six dépasse 2 s (2 059 ms). La mesure exclut le temps Windows avant Main. Le parc est indexé à la demande et les ressources lourdes ne sont ouvertes que pour le véhicule choisi.

## Catalogue et usage

Le premier inventaire de 777 profils externes prend 5 634 ms, sa relecture 83 à 86 ms. Deux modèles intégrés s’y ajoutent. Les 645 alias locaux restent distincts des associations aux jeux. Aucun ajout de ces alias au catalogue ACR. La bibliothèque affiche 134 modèles distincts, avec recherche, marque, provenance et favoris. Ouverture avec index en mémoire en 212 ms et filtrage « Audi quattro » en 23 ms pour deux résultats, hors fin du décodage des vignettes.

La sélection d’Assetto Corsa relançait l’inventaire et créait toutes les cartes. L’inventaire est maintenant asynchrone, réutilisé puis renouvelable avec « Actualiser les voitures ». Les rangées sont virtualisées. Sur un aller-retour AC → ACR → AC → ACR, les durées sont passées de 4 578 / 206 / 1 090 / 98 ms à 617 / 39 / 39 / 35 ms. Le premier accès dépasse 200 ms. Le filtre Audi du catalogue AC ramène 429 entrées à 7 en 42 puis 9 ms. Ces essais ponctuels dépendent des caches.

## Contrôles et limites

- Compilation Release x64 sans erreur ni avertissement. 236 tests ciblés réussis sur une révision intermédiaire, puis 40 réussis sur la dernière passe, avec recouvrement. Le projet de tests signale un paramètre inutilisé dans `Studio3dExtensionTests`. Le test du calque vide a d’abord échoué. Le cadrage sur la page corrige le prélèvement transparent.
- Le lanceur ouvre deux fichiers avec espaces et accents. Fermer un onglet inactif préserve la fenêtre active. Annuler, abandonner, enregistrer et revenir à l’accueil ont été exercés sur des documents témoins. Le mécanisme conserve une fenêtre native par éditeur. À la fermeture de l’actif, ODL réactive le suivant avant fermeture. La stabilité d’un identifiant de fenêtre unique et l’absence de scintillement ne sont pas acquises.
- Disposition restaurée, commande volontaire de réinitialisation, test de persistance et conservation de l’historique et du zoom. Contrôle des menus horizontaux et verticaux sur un logo. Découpe bitmap existante remise à disposition, trois directions, pièces indépendantes, annulation et relecture. Import direct sur calque verrouillé, transparence, rotation de la même image sur l’Audi en partagé, 2D et partagé après utilisation du pot de peinture. Le défaut de rotation initial reste à reproduire sur les fichiers d’origine.
- Pipette sans sélection sur ivoire, calque vide et moyenne testés. Survol, HEX copiable, alpha, couleurs récentes et accès à la palette personnelle ajoutés. Vérification manuelle encore nécessaire sur les autres formats et empilements. Enregistrer sous accepte le remplacement d’une création réutilisée, revient au sélecteur après refus et protège la conversion V1. La commande Enregistrer réutilise le chemin courant.
- [Bibliothèque 3D](../artifacts/V1-002/proof/modeles.png), [atelier rouge 1920](../artifacts/V1-002/proof/audi-1920-Sport.png), [clair 3440](../artifacts/V1-002/proof/audi-3440-Light.png) et [sombre 3440](../artifacts/V1-002/proof/audi-3440-Dark.png). Les captures montrent la zone cliente. Contrôles sur écrans 1920 × 1080 et 3440 × 1440 dans les trois thèmes. En 2560 × 1600 à 150 %, seule la disposition Windows a été simulée, avec des largeurs logiques de 527 et 433 pour la 3D et les UV. Aucun écran disponible à cette hauteur. Restent la validation visuelle, les changements de DPI réels, la persistance sur tous les parcours et la fluidité du défilement.

## Reprise

Le [banc Windows](../Qualification/V1-2D/Measure-StudioLoad.ps1) crée un profil de preuve séparé sous `artifacts\V1-002` et garde les traces JSON et un CSV versionné. Hors banc, seule la définition de `ODL_TIMINGS` vers un dossier local active les mesures. Aucun envoi de données.

```powershell
& .\Qualification\V1-2D\Measure-StudioLoad.ps1 -Vehicle ac-ks-audi-sport-quattro-rally,formula -WarmRuns 3
```

**À reporter dans ODG et ODV après comparaison.** Réutiliser les scénarios de priorité du clic droit sur guide, de réouverture des barres et panneaux, de fermeture inactive et de refus de remplacement. Vérifier la parité de l’import direct avec création de calque et annulation unique, et de la pipette composite sans sélection. Les moteurs de découpe sont déjà communs. Vérifier la présence de la commande et les trois scénarios de séparation. Ne pas transférer la logique véhicule et atlas.

**Suite du lot.** Qualifier les points ouverts de A avant consolidation. Les travaux sur l’index et le filtrage couvrent une partie de B. Restent la bibliothèque UV complète, les associations et le nommage à l’installation, les aides visuelles de symétrie et la revue linguistique. La phase C (palettes, finitions, couleurs liées et répétitions) et la campagne générale restent à faire. La candidate n’est pas validée pour remplacer la Release.
