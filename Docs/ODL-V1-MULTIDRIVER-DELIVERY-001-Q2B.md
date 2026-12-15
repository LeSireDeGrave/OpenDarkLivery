# Q2B · Variantes d’équipe et recette finale 2D

15 décembre 2026 · Référence Git `8f34347f966543cac7d76efef3367811aaae2e45` · [Maquette approuvée](ODL-V1-MULTIDRIVER-DELIVERY-001-proposition.html) · [Q2 initial](ODL-V1-MULTIDRIVER-DELIVERY-001.md) · [Preuves locales](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/)

## Décision

**Qualification locale réussie. Promotion en attente du verdict propriétaire en jeu.** La fabrication Q2B a été lancée sur un profil isolé. Le Bureau conserve la version canonique optimisée antérieure à Q2B. Les installations personnelles et les profils de simulateurs ne servent pas de destinations de recette.

| Campagne sur la même fabrication | Résultat et preuve |
|---|---|
| Référence générale | [568 sur 568, zéro échec et zéro scénario ignoré](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/final.trx) |
| Recettes conditionnelles après le dernier changement produit | [41 sur 41, réparties dans 27 fichiers TRX](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/controle568.csv). Ces scénarios appartiennent déjà à la référence générale |
| Graphisme Q1 | [42 sur 42](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/graphique2/tests.log) |
| Trois pilotes sur six profils | [18 sur 18, empreintes et transactions vérifiées](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/18.csv) |
| Édition Q2B et persistance | [Geste, isolation et composition](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/atelier/UX.log) · [Dissociation V6](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/Persistence.log) |
| Sélection et rendu en jeu | Aucun verdict recueilli. Les six lignes restent ouvertes |

Le contrôle a rapproché les noms de scénarios des 568 références et vérifié les compteurs avant d’accepter la matrice. Les 14 journaux des bancs graphiques, de livraison et de mesure désignent le même module. Aucun échec neutralisé.

## Fabrication

La DLL porte le SHA-256 `7E119EEF914EAC2587FF600FB214F62047FA94306DD0FB2A3CD45FC16D812701` et le MVID `edf0a9968d71422a9b25858588a52121`. La comparaison des [102 empreintes](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/versions.csv) couvre les fichiers du banc et du répertoire de compilation. Cinq diffèrent de la version canonique de départ. Le produit compile sans avertissement. Le banc général signale un paramètre inutilisé dans un ancien test d’extension. Aucun développement 3D ou AutoMesh, aucun changement de charte.

## Fenêtre native

[Sport, 1 080 × 730](ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/Sport.png) · [Clair, 1 080 × 730](ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/Light.png) · [Système, 540 × 590](ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/System.png) · [Canevas avec pilote actif](ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/Atelier.png)

![Pilotes, personnalisations et export séparé](ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/Sport.png)

La liste permanente place le maître avant les pilotes. La fiche de droite regroupe l’identité et les propriétés. La recherche porte sur le nom, le contenu texte et le calque. Le filtre distingue Hérité, Personnalisé et Propre. La flèche de chaque champ numérique, du fond ou du texte rétablit l’héritage. Pour la visibilité, choisir « Héritée ». La sélection d’export se fait dans une boîte distincte. À 540 pixels, les propriétés passent sous la liste des objets. Seule la fiche de droite doit défiler pour les atteindre. Le rail et les commandes de validation restent accessibles.

Dans « Éditer dans l’atelier UV », le numéro et le nom du pilote apparaissent dans le bandeau. Le geste agit sur l’objet ou sur la racine du groupe pointé. Choisir Déplacer, Dimensions ou Rotation et glisser sur le canevas. Un cadre matérialise la transformation avant le relâchement. Le rendu de travail suit la taille de la fenêtre. La sortie suit le profil du véhicule. L’édition d’un enfant du groupe reste accessible par ses propriétés. « Objets propres dans l’atelier » donne accès au calque personnel.

## Contrôles graphiques

| Recette | Vérification | Preuve |
|---|---|---|
| Q2B-UX | Trois thèmes, recherche sans résultat, trois filtres, réinitialisation de X avec angle conservé, passage direct à Lina 07 | [Banc natif](../Qualification/V1-2D/DeliveryQ2/Q2B.cs) et [journal](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/atelier/UX.log) |
| Q2B-GESTE | Appui, mouvement et relâchement Avalonia. Déplacement de 11 mm en X et 14 mm en Y. Comparaison des rendus de Lina, des deux autres pilotes et du maître en 1 024. Annulation et rétablissement exacts. Dimensions, rotation et objet propre exercés par la commande du canevas | [Mise en œuvre](../Preparation/ODG-Reprise/MainWindow.VariantCanvas.cs) |
| Q2B-COMPOSITION | Groupe imbriqué, logo vectoriel, image RGBA translucide, enfant recoloré, clone lié retourné, calque exclu et transformations locales. L’identité de la source et le miroir persistent. Modification du guide refusée | [Projet V6 de contrôle](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/atelier/UX/Groupes.odl) |
| Q2B-FIDÉLITÉ | Même empreinte RGBA 4 096 × 4 096 avant enregistrement, après réouverture et après dissociation. La réinitialisation modifie le rendu, son annulation le restitue | `2844E5C0AD1ADAADBBE7F42B3776AAD7E7BBEE36EB2D9AC3784C0DF2C6284F1F` |
| Q2B-UV | Sélection directe et peinture protégée sur Porsche, contrôle de l’alpha protégé, guide d’équipe intact | [cas559](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/cas559.trx), [cas15](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/cas15.trx), [Q1-15](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/graphique2/tests.log) |

Le banc utilise un projet témoin Q2 ouvert en lecture et enregistre le montage sous un autre nom. L’empreinte RGBA concerne les pixels bruts de cette composition. Les profils de jeu peuvent recomprimer ou séparer les cartes. L’égalité des octets entre deux formats différents ne constitue donc pas le critère de cette recette. Les trois projets Q1, leurs neuf exports et le témoin Q2 ont conservé leurs empreintes.

Une seconde recette sur [l’équipe EVO](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/EVO/Equipe.odl) a comparé 141 éléments de la variante dissociée après sa réouverture. [Aucune différence de graphe ou de pixel](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/Persistence.log) à 4 096 × 4 096. SHA-256 RGBA `AE2C0CA439739154FA4ADA41BE6DA739EE7FC0D7159516FF8796DAEDC37D82F8`. La recette vérifie aussi le blocage de la suppression d’un objet personnalisé, le signalement d’un objet absent, le renommage, l’identité stable du paquet et l’indépendance après dissociation.

## Livraison des trois pilotes

[Inventaire des 18 paquets](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/18.csv) · [Lina 07](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/EVO/Lina.png) · [Nuno 28](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/EVO/Nuno.png) · [Iris 91](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/EVO/Iris.png)

Dans chaque répertoire de jeu, les dossiers `Variante-001-…`, `002` et `003` concernent respectivement Lina Morel, Nuno Silva et Iris Klein. Les 36 fichiers de sortie totalisent 522 171 946 octets. Les 18 transactions locales ont testé l’écriture, les empreintes, une destination modifiée entre contrôle et écriture, un chemin incompatible et la restitution de l’état initial. Les assistants propres à chaque jeu ont des portées différentes.

| Simulateur et paquets | Export des trois pilotes | Contrôle isolé | Sélection en jeu | Rendu en piste |
|---|---|---|---|---|
| [Automobilista 2](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/AMS2/) | 3 BODY DDS, Mercedes-AMG GT3 Evo | [Refus sans slot, puis slots 51, 52 et 53 sur copie](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/AMS2.log) | À vérifier | À vérifier |
| [Le Mans Ultimate](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/LMU/) | 3 paires de TGA pour Porsche RSR | [Transfert et restauration sur copie](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/LMU.log). Un pilote par emplacement, noms de cartes fixes | À vérifier | À vérifier |
| [Project Motor Racing](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/PMR/) | 3 ZIP distincts, Porsche 992 | [Relecture du véhicule et du nom, transaction ZIP locale](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/PMR.log). Profil mods réel inchangé | À vérifier | À vérifier |
| [Assetto Corsa](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/AC/) | 3 DDS Abarth 500 | [Copie du garage et restitution du DDS d’origine](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/AC.log). Graphisme GT adapté au témoin constructeur en mémoire, raccords UV à contrôler | À vérifier | À vérifier |
| [Assetto Corsa EVO](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/EVO/) | 3 jeux de cartes C et D avec manifeste, Porsche 992 Cup | [Garage témoin compatible, transfert et restauration](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/EVO.log). Vérifier l’association au véhicule enregistré avant tout transfert réel | À vérifier | À vérifier |
| [Assetto Corsa Rally](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/Rally/) | 3 jeux Peugeot 306, carrosserie, vitres, icône et JSON | [Création, mise à jour et restauration dans un répertoire isolé](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/Rally.log) | À vérifier | À vérifier |

La [recette de série](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/livraison/UI.log) exerce l’annulation avant écriture, le choix de Lina et Iris, l’arrêt après le premier pilote et la reprise sans réécriture du premier résultat. Elle vérifie aussi une collision, l’export de tous les pilotes et la reprise des erreurs.

### Verdict propriétaire

1. Utiliser un profil de recette et un emplacement libre adapté au véhicule de la ligne. Conserver la sauvegarde. En cas de conflit, interrompre le transfert. Aucun paquet ne doit remplacer une livrée personnelle.
2. Choisir la voiture puis la livrée. Relever séparément sa présence dans le sélecteur et son aspect sur piste. Contrôler les mêmes sponsors communs, le numéro, le nom, les couleurs, le drapeau et le sponsor personnel. Attendus pour Lina, Nuno et Iris respectivement 07 / France / Aster, 28 / Portugal / Brisa et 91 / Allemagne / Kern.
3. Vérifier les raccords sur les ouvrants, les vitres, les transparences et les zones protégées. Restaurer l’état initial avant de réutiliser le même emplacement.
4. Retour attendu par simulateur et pilote sous la forme « version du jeu · voiture · pilote · sélection oui/non · rendu conforme/défaut · capture si défaut ». Aucune publication en ligne.

## Mesures de série

Le banc utilise la scène GT et le profil EVO 4 096. Les durées cumulent uniquement les appels d’export, sans préparation des pilotes, calcul externe des empreintes ni retrait des fichiers de mesure. Chaque palier a son processus. La mesure a eu lieu pendant les autres recettes, une fois par palier. La RAM de départ et le pic résident couvrent le processus entier. Les Mo sont décimaux.

| Pilotes | Durée | RAM départ / pic (Mo) | Mémoire privée finale (Mo) | Octets produits | Moyenne par pilote |
|---:|---:|---:|---:|---:|---:|
| [1](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/perf1.log) | 6,722 s | 958,9 / 1 169,2 | 1 009,1 | 1 358 577 | 6,722 s |
| [3](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/perf3.log) | 21,677 s | 1 004,2 / 1 211,6 | 890,4 | 4 081 793 | 7,226 s |
| [10](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/perf10.log) | 70,598 s | 828,7 / 1 334,0 | 1 189,4 | 13 610 989 | 7,060 s |
| [32](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/perf32.log) | 232,175 s | 1 337,1 / 1 799,4 | 914,0 | 43 492 319 | 7,255 s |

À 32 pilotes, les allocations managées cumulées représentent 7 483 671 424 octets. L’export traite un pilote à la fois. Aucun plafond de variantes ou de résolution n’a été ajouté. Le banc retire chaque paquet de mesure après vérification. Les trois paquets par simulateur restent disponibles pour la recette visuelle.

## Bureau, retour arrière et stockage

- [Exécutable Q2B sur profil isolé](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/lancement.log). Fenêtre réactive, sortie 0. Une première comparaison de chemins avec séparateurs différents a échoué dans le script. Le contrôle a été répété avec les chemins normalisés.
- [Raccourci Bureau et registre de lancement](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/installation.json). Le lanceur synchronise le contenu de la compilation Release. Pour éviter une promotion implicite, les cinq binaires spécifiques Q2B ont été sauvegardés puis les cinq fichiers correspondants de la version canonique ont été remis dans le répertoire lu par le lanceur. La première demande de fermeture était prématurée. Après initialisation, fermeture normale et second lancement réussi. Les 102 empreintes sont identiques à la version de départ. Le cache actif est `E:\OpenDarkLivery\Development\desktop-runtime\release-acf90c1deff147cded3136af809a14eebf09c713a6d6e8e74fa462fd89b72147`. Le lanceur a retiré son ancien cache. Le chemin consigné dans le rapport de performance reste historique.
- Le retour arrière antérieur est conservé dans `E:\OpenDarkLivery\Recovery\avant-PERFORMANCE-CLONES-001-C1D9A3087CD3`. La reconstruction de la candidate a été vérifiée par empreinte sur les 97 fichiers communs et les [cinq fichiers distincts](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/delta-Q2B/). Pour la promotion ultérieure, contrôler les deux colonnes du manifeste et préserver les cinq originaux avant bascule. Un nouveau build pourrait produire une autre empreinte.
- Les [150 copies du banc](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/copies-banc.csv), les [36 copies de transactions](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001-Q2B/copies-identiques.csv) et les deux entrées temporaires PSD et TGA ont été retirées après comparaison, soit 1 492 243 992 octets. Les paquets de mesure ont été retirés séparément. Les projets, témoins conditionnels, sorties de recette et journaux distincts sont conservés. Le répertoire smoke contient la preuve du premier essai UX, distinct de la campagne finale. Le répertoire run contient le banc résiduel, sans ses 150 dépendances dupliquées.
- Au relevé de clôture, le dossier Q2B sur E représente 1 442 fichiers et 2 977 644 987 octets logiques. La variation de l’espace utilisé sur tout le volume est de +824 918 016 octets sur C et +2 975 780 864 sur E. Ces variations incluent les autres activités du poste. Les quatre captures de référence ont été déplacées dans Docs et contrôlées par SHA-256.

Aucun commit ni push. La validation visuelle dans les jeux reste la seule étape de recette soumise au propriétaire. Aucun autre lot n’a démarré.

