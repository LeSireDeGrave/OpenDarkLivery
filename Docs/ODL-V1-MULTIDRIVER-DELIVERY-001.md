# Q2 · Variantes liées et livraison multipilote

15 décembre 2026 · OpenDarkLivery V1 2D · Référence Git `8f34347f966543cac7d76efef3367811aaae2e45`

[Maquette approuvée](ODL-V1-MULTIDRIVER-DELIVERY-001-proposition.html) · [Banc de qualification](../Qualification/V1-2D/DeliveryQ2/README.md) · [Registre](REGISTRE-FONCTIONNEL.md) · [Feuille de route](FEUILLE-DE-ROUTE.md)

## Décision de livraison

La candidate de travail reste distincte de la Release canonique optimisée. La validation visuelle dans les jeux appartient au propriétaire. Aucun envoi en ligne, aucune modification de la charte, de Studio 3D ou d’AutoMesh. Les six profils restent actifs. Aucun autre lot n’est engagé.

La DLL 2D des mesures et des premières campagnes porte l’empreinte SHA-256 `05399B4A5F06CF97CCB57E3C52542D6129378D46D7B10BDD183957CDFFEC4283`. Les preuves locales sont dans [l’espace de qualification Q2](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001/). Les chemins relatifs des journaux ci-dessous partent de cette racine. Les fichiers sources des jeux et les projets privés ne sont pas distribués.

La candidate corrective porte l’empreinte `62FDC216EC1D1BE600E811413FED936178B048A2B68889B9542AEEC415F79684` et le MVID `3f2c8d866846474da40f4bce7daa6c9f`. Elle mesure aussi les textes des calques personnels invisibles après ouverture. La candidate n’est pas installée dans le répertoire canonique.

## Ce qui existait et ce qui change

| Domaine | Comportement initial | Candidate Q2 et preuve |
|---|---|---|
| Modèle | Un tableau de variantes par livrée, un calque personnel facultatif et des calques de décoration communs. Limite de 128 dans la fenêtre et la validation. | Le même [LiveryVariant](../Preparation/ODG-Reprise/Core/LiveryProject.cs) porte une identité, des écarts facultatifs et les références aux calques propres. Limite retirée. Le contrôle 129 porte sur la validation du modèle. |
| Identité | Nom de variante et champs pilote, numéro, pays, sponsor et catégorie. | Les variables `{pilote}`, `{numero}`, `{pays}`, `{sponsor}` et `{categorie}` restent utilisables. Le drapeau est un graphisme du calque personnel. La saisie du pays ne télécharge aucune ressource. |
| Décoration | Les objets communs se propagent. Les couleurs, logos et textes supplémentaires passent par le calque personnel. | [Écarts par identifiant d’objet](../Preparation/ODG-Reprise/Core/VariantChange.cs), déplacements en mm, dimensions relatives indépendantes, angle relatif, opacité, visibilité, fond uni et texte selon le type. Les images, motifs et sponsors propres restent éditables dans leur calque. |
| Rendu | La sélection du pilote filtre les calques et résout les variables. | [Projection de rendu](../Preparation/ODG-Reprise/Services/RasterExportScene.cs) appliquée aux copies temporaires, avec opacité de groupe. Aucune copie complète du projet à la création d’un pilote. Les pixels des images clonées restent partagés. |
| Gestion | Créer, modifier le nom et les champs, choisir un calque, supprimer sous conditions. | [Fenêtre existante](../Preparation/ODG-Reprise/MainWindow.LiveryEditing.cs) et [commandes Q2](../Preparation/ODG-Reprise/MainWindow.Variants.cs). Dupliquer, réinitialiser, dissocier et supprimer passent par l’historique. |
| Livraison | Choix individuel ou série entière, arrêt au premier échec. Destinations de profil indépendantes du calque. | [Sélection distincte de l’édition](../Preparation/ODG-Reprise/MainWindow.LiveryExport.cs), dossier choisi, traitement séquentiel, reprise dans le dialogue de résultats. L’export en série produit des dossiers, sans installation en masse. |

### Utilisation et conflits

1. Dans **Variantes d’équipe**, enregistrer les pilotes, puis sélectionner un objet de la décoration maître. Une valeur vide suit le maître. Saisir les valeurs locales et utiliser **Enregistrer les écarts** avant de changer d’objet. **↶ Maître** efface une valeur. Terminer par **Appliquer au projet**.
2. **Éditer le calque personnel** donne accès aux ajouts propres. Vérifier le résultat composé dans **Texture finale** avec le sélecteur du pilote. Le canevas de création reste celui des objets sources. Les écarts ne constituent pas une seconde scène à éditer directement.
3. Une modification de sponsor conservant son identifiant suit le maître sauf aux propriétés surchargées. Un remplacement par un autre objet ne reprend pas automatiquement les écarts. La suppression directe d’une source personnalisée ou de son calque est refusée. Annuler, réinitialiser les écarts ou dissocier la variante pour conserver sa décoration. Une référence perdue par une autre opération bloque le préflight. Le dialogue permet d’abandonner explicitement l’écart orphelin.
4. Les écarts d’un groupe se composent avec ceux des descendants. Les déplacements suivent le repère du document. La conservation de la position absolue lors de tous les remaniements de groupes reste à contrôler. Les calques techniques, les tuiles raster et la peinture de base ne sont pas des cibles d’écart individuel.
5. Le maître est le document lui-même. Il n’existe pas de commande séparée pour le supprimer des variantes. La dissociation conserve la décoration sous forme de calques locaux. Le véhicule, le fond technique et les protections du projet restent partagés. La réinitialisation complète retire les ajouts personnels et les champs pilote après confirmation, conserve le nom et rétablit le lien. Annuler et rétablir agissent dans la session courante.
6. Chaque dossier de série reçoit le rang d’origine et un suffixe aléatoire. Une collision échoue sans remplacement. Un fichier à mettre à jour dans une installation relève de la confirmation et de la sauvegarde du parcours du simulateur. La reprise concerne le dialogue ouvert. Il n’y a pas de reprise persistante après extinction du processus.

## Équipe de qualification

| Pilote | Pays | N° | Sponsor | Particularité |
|---|---|---|---|---|
| Lina Morel | France | 07 | Aster | Turquoise, bandeau déplacé, redimensionné, incliné, couleur locale |
| Nuno Silva | Portugal | 28 | Brisa | Orange, bandeau commun masqué |
| Iris Klein | Allemagne | 91 | Kern | Violet, couleur du bandeau héritée, opacité et décalage locaux |

Les marques et les signes nationaux stylisés sont créés pour la recette. Le projet GT Q1 fournit la décoration commune à 48 clones. Le changement de couleur du bandeau doit modifier uniquement le rendu d’Iris. L’annulation et le rétablissement doivent restituer les trois empreintes. La dissociation de Lina doit ensuite conserver son rendu malgré une nouvelle modification du maître.

## Captures réelles et fichiers de recette

[Dialogue d’équipe](ODL-V1-MULTIDRIVER-DELIVERY-001/dialogue.png) · [Lina 07](ODL-V1-MULTIDRIVER-DELIVERY-001/Lina.png) · [Nuno 28](ODL-V1-MULTIDRIVER-DELIVERY-001/Nuno.png) · [Iris 91](ODL-V1-MULTIDRIVER-DELIVERY-001/Iris.png)

![Texture finale de Lina dans l’atelier 2D](ODL-V1-MULTIDRIVER-DELIVERY-001/Lina.png)

Ces captures proviennent de la fenêtre Avalonia de la candidate. La barre d’état reprend la référence du dépôt. Le MVID affiché identifie le module de travail. [Projet équipe V6](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001/livraison/EVO/Equipe.odl) · SHA-256 `E513EB523998C8E4B632AF904C5D9BAF126373B2F243849D46FACE4715EB7B5B`. Ouvrir ce projet avec la candidate Q2 pour conserver les nouveaux champs.

## Matrice des six simulateurs

Les preuves se trouvent dans [livraison](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001/livraison/). Pour chaque ligne, le journal donne les noms de dossiers, tailles et SHA-256 du paquet par pilote. La création et la personnalisation ont été exercées en mémoire sur les six profils. La recette de sauvegarde d’équipe est celle d’EVO. Les paquets sont préparés dans des sous-dossiers distincts. Aucune destination utilisateur active n’a été modifiée.

| Simulateur et preuve | Variantes et textures | Paquet ou mécanisme natif | Installation et restauration en local isolé | Sélection / rendu en jeu |
|---|---|---|---|---|
| Automobilista 2 · `AMS2.log`, `Slots.log` | 3 BODY DDS, 50 332 080 octets au total | Mercedes-AMG GT3 Evo, gabarit 1 024 × 1 536, résolution de sortie du profil. Le DDS seul ne sélectionne aucun slot. | Refus sans slot, puis vérification des slots 51, 52 et 53 du build reconnu, préparation de l’override et retour à l’état initial sur copie. | À confirmer / à confirmer |
| Le Mans Ultimate · `LMU.log` | 3 paires de TGA 4 096, 352 321 644 octets | Porsche RSR, `customskin.tga` et `customskin_region.tga`. Noms fixes du showroom. | 3 transferts et restaurations en bac à sable. Présenter un pilote à la fois sur un même emplacement. | À confirmer / à confirmer |
| Project Motor Racing · `PMR.log` | 3 atlas 4 096 intégrés, 2 173 311 octets | Porsche 992, 3 ZIP avec identités distinctes. Réouverture et contrôle du véhicule par PmrLivery. | 3 transactions ZIP isolées avec restauration. Aucune activation du profil mods réel. | À confirmer / à confirmer |
| Assetto Corsa · `AC.log` | 3 DDS 2 048, 12 583 296 octets | `SkinBase_DEFAULT.dds` pour Abarth 500. Le banc réutilise le graphisme GT et substitue en mémoire la référence constructeur. | 3 peaux témoins dans des garages isolés, transfert AcDelivery et restitution exacte du DDS constructeur. Aucun verdict esthétique sur ce changement d’UV. | À confirmer / à confirmer |
| Assetto Corsa EVO · `EVO.log` | 3 jeux 4 096, 4 093 482 octets | 992 Cup, cartes C et D et manifeste externe. SavedCar compatible nécessaire. | Garage absent ou incompatible refusé lors du premier passage. Avec le témoin compatible, 3 installations, mises à jour et restaurations isolées. | À confirmer / à confirmer |
| Assetto Corsa Rally · `Rally.log` | 3 jeux 4 096, 100 668 146 octets | Peugeot 306, DDS carrosserie et vitres, icône et JSON. Dossier propriétaire par variante. | 3 créations, mises à jour, restaurations via RallyDelivery.Install et Restore. L’appel actif Commit et le lancement du jeu n’ont pas été exercés. | À confirmer / à confirmer |

La publication en ligne est exclue pour les six lignes. Le changement de nom d’une variante Rally peut conduire à un nouveau dossier puisque le parcours existant utilise son nom. Les slots AMS2 et les destinations du showroom LMU ne sont pas alloués automatiquement par une série. Les tests de transaction générique ont aussi contrôlé le refus d’un état périmé et d’une destination pointant sur un fichier.

### Procédure de verdict propriétaire

1. Pour le jeu choisi, utiliser une destination de test et identifier l’état initial à restaurer. Si aucun emplacement de test n’est disponible, conserver le statut en attente. Ne pas copier un dossier de série entier dans le jeu.
2. Choisir le véhicule du tableau et le pilote dans la candidate. Contrôler le chemin affiché avant confirmation. AMS2 demande un slot reconnu, LMU le showroom, PMR un profil mods, AC une peau de test, EVO une voiture sauvegardée compatible, Rally le dossier de la 306. Si le jeu exige sa fermeture, le quitter avant le transfert.
3. Dans le simulateur, relever séparément la disponibilité de la livrée et son affichage sur le véhicule. Vérifier les deux flancs, le numéro, le nom, les couleurs, la présence du sponsor individuel, les zones protégées et l’absence de motifs d’un autre pilote. Tester successivement 07, 28 et 91. Les signes de qualification n’ont pas été ajustés manuellement à chaque îlot des six véhicules.
4. Revenir à la version initiale par le parcours de restauration applicable. Consigner jeu, véhicule, pilote, emplacement, sélection oui/non, affichage conforme/non, restauration et éventuelle capture. Le verdict en jeu reste ouvert jusqu’au retour du propriétaire.

## Anomalies et contre-épreuves

| Constat | Traitement et preuve |
|---|---|
| Limite de 128 variantes | Suppression des deux contrôles. 129 entrées validées et export chronométré jusqu’à 32. |
| Source commune masquée par un panneau dans la première scène d’essai | Positionnement corrigé dans le banc en tenant compte du centre des rectangles. Le retour à la couleur héritée modifie le rendu sans réinitialiser le décalage. |
| Décalage des clones à la réouverture d’une variante dissociée | Les textes du calque personnel masqué conservaient des dimensions estimées. Sur 16 777 216 pixels RGBA, 227 832 différaient avant correction, avec un écart maximal de 244 sur un canal. Après mesure des textes avant calcul des pivots, 141 objets contrôlés et zéro pixel différent. Voir `livraison/Persistence.log`. |
| Décoration modifiée après dissociation des clones de groupes | La contre-épreuve GT a d’abord échoué. Les clones internes sont recréés sur la source locale disponible, les autres projections conservent leur transformation effective. Les empreintes avant et après dissociation sont identiques dans `livraison/EVO.log`. |
| Risque de cibler le même paquet PMR ou le même propriétaire EVO | Identité dérivée du projet et de la variante dans les assistants concernés. Les paquets PMR sont distincts et les tests EVO passent avec un garage compatible. |
| Série sans sous-sélection ni reprise | `livraison/UI.log` confirme l’annulation sans sortie, la sélection 1 et 3, l’interruption après 1, la reprise de 3 seule et la conservation des empreintes. Collision forcée refusée. Destination absente signalée puis 3 succès après création du dossier et reprise. |
| Banc lancé avec une mauvaise racine puis une ancienne signature du constructeur | Campagnes invalidées conservées séparément. Après reconstruction du banc, `final.trx` donne 568 réussites sur 568. Le banc graphique de Q1, avec contrôle d’identité adapté à la nouvelle DLL, donne 42 réussites et zéro échec dans `graphique/tests.log`. |

## Mesures de série

Candidate de mesure 05399B4A, avant le dernier correctif de réouverture des calques masqués. Projet GT AC EVO de 4 096 × 4 096 px. Un processus Windows par palier, trois fichiers par pilote. Les journaux `livraison/perf1.log`, `livraison/perf3.log`, `livraison/perf10.log` et `livraison/perf32.log` conservent les tailles et SHA-256 individuels. Le banc additionne les durées du chemin produit de préflight, rendu, encodage, écriture et vérification. La création des variantes et la suppression des résultats reproductibles sont exclues.

| Pilotes | Temps | RAM initiale / pic en Mo | Fichiers | Octets produits |
|---:|---:|---:|---:|---:|
| 1 | 7,340 s | 551 / 824 | 3 | 1 358 577 |
| 3 | 22,831 s | 668 / 1 322 | 9 | 4 081 793 |
| 10 | 77,378 s | 818 / 1 343 | 30 | 13 610 989 |
| 32 | 234,820 s | 1 276 / 1 709 | 96 | 43 492 319 |

Les Mo sont décimaux. Le pic est celui du processus entier. À 32 pilotes, les allocations managées cumulées atteignent 7,48 Go. L’encodeur traite un pilote à la fois. La mémoire initiale augmente toutefois avec la préparation des calques et l’historique. Une mesure par palier sur une machine occupée, pendant des recettes conditionnelles, ne suffit pas à garantir une durée. Les chiffres mesurent les octets écrits dans les paquets, sans arrondi aux unités d’allocation du volume. Les fichiers de mesure ont été retirés après vérification.

Les journaux `perf*.log` à la racine concernent la première candidate `3646C367CC2D5FA6E0A099D8710AA1332F188261361624E87B7C0D01C092C2DE`. Elle avait donné 6,935, 20,968, 64,670 et 206,608 secondes sur une scène antérieure à la correction des textes et des numéros. Ces deux campagnes ne constituent pas une comparaison à charge identique.

## Validation du correctif et preuves finales

- **Général**. Le rapprochement des noms dans `post.trx` et `controle568.csv` confirme 568 scénarios réussis sur 568, sans scénario ignoré. La campagne conditionnelle supplémentaire a exercé 41 témoins sur la candidate 05399B4A. Elle figure dans les fichiers `cas*.trx`. Elle n’a pas été répétée intégralement avec les ressources externes après la dernière correction.
- **Graphisme**. Le journal `graphique2/tests.log` donne 42 contrôles Q1 réussis sur 42 pour le correctif 62FDC216. Vérification finale des 102 fichiers canoniques, des 3 projets Q1 et de leurs 9 exports. Aucune différence d’empreinte.
- **Édition**. [Propriétés personnalisées dans la fenêtre réelle](ODL-V1-MULTIDRIVER-DELIVERY-001/ecarts.png). Le journal `livraison/Persistence.log` couvre la sélection, le renommage, l’identité stable, le refus de suppression, le préflight d’un écart orphelin et la suppression de variante annulée. La [variante dissociée réouverte](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001/livraison/Persistence/Independante-51b1cd0b886145398489e5f2995ab33f.odl) conserve l’empreinte RGBA `AE2C0CA439739154FA4ADA41BE6DA739EE7FC0D7159516FF8796DAEDC37D82F8` avant et après sauvegarde. Une nouvelle modification du maître affecte Iris et laisse Lina inchangée.
- **Livraison**. [Journaux de validation et captures du correctif](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001/validation/). La nouvelle équipe produit 15 paquets identiques octet pour octet sur cinq profils. Les trois nouveaux ZIP PMR ont des identifiants propres. Le lecteur PMR retrouve le véhicule et le nom de chaque variante. Le dialogue de série réussit de nouveau les essais de sélection, annulation, collision, interruption et reprise. Les installations isolées décrites dans la matrice ont été effectuées pendant la campagne de mesure.
- **Réserves**. La validation en jeu reste à fournir. Les tests de dissociation ne couvrent pas exhaustivement les groupes imbriqués avec remaniement de parent, les clones intercalques, les compositions raster à masque et les objets dynamiques combinés. La série mesure les profils indiqués, sans extrapolation aux autres véhicules ni à une publication en ligne.

## Stockage et intégrité

Au dernier relevé, le dossier de qualification Q2 sur E occupait 3 302 765 471 octets logiques pour 2 763 fichiers. Ce total comprend les corpus conditionnels, les captures, les projets et les paquets. Le volume libre est passé de 736 382 005 248 à 739 139 952 640 octets sur C et de 1 770 131 759 104 à 1 766 819 336 192 octets sur E. Les variations des volumes incluent les autres activités du poste.

Les paquets de mesure ont été retirés après contrôle. Les manifestes `copies-identiques.csv` et `copies-banc.csv` recensent 36 copies temporaires et 150 dépendances dupliquées retirées, soit 1 384 659 475 octets. Les originaux vérifiés restent disponibles. La revue automatique a refusé la suppression de 63 autres textures, soit 820 682 184 octets, car leur appartenance éventuelle à des paquets et projets de recette empêche de garantir une suppression sans perte de fonctionnalité. [Inventaire conservé](file:///E:/OpenDarkLivery/Development/qualification/ODL-V1-MULTIDRIVER-DELIVERY-001/inventaire-textures-conservees.csv). Aucun nettoyage de projets personnels, aucun commit et aucun push.
