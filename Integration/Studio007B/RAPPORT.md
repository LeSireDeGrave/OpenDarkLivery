# OpenDarkLivery · Intégration 007B

**Prototype documentaire isolé. Adoption du schéma en attente de validation.** Le point d’entrée demeure OpenDarkLivery sous Avalonia. Les deux véhicules sont accessibles sur l’accueil. Les nouveaux fichiers comportant une relation de projection doivent être ouverts avec la candidate B. Conserver les originaux V6 et utiliser Enregistrer sous pour les essais.

[Lancer 007B](Lancer-007B.cmd) · [Galerie de 15 captures](file:///E:/OpenDarkLivery/Development/qualification/Integration007B/preuves/Captures.html) · [Mesures](file:///E:/OpenDarkLivery/Development/qualification/Integration007B/preuves/mesures.json) · [Vérification indépendante](file:///E:/OpenDarkLivery/Development/qualification/Integration007B/preuves/verification.json)

## Parcours courant

1. Ouvrir la [Zhonghua](file:///E:/OpenDarkLivery/Development/qualification/Integration007B/preuves/zhonghua.odl), la [Formula K](file:///E:/OpenDarkLivery/Development/qualification/Integration007B/preuves/formula.odl) ou le [groupe avec texte et clone](file:///E:/OpenDarkLivery/Development/qualification/Integration007B/vierge-zhonghua/Groupe-texte-clone.odl). On peut aussi partir des cartes de l’accueil.
2. Sélectionner un graphisme dans le canevas ou les calques ODL. Cliquer sur la carrosserie ou faire glisser **Déposer sur la voiture** vers la cible. Un second clic replace la projection associée. Maj + clic ajoute une autre occurrence volontaire depuis la source.
3. Déplacer par le centre du cadre, tourner avec la poignée supérieure, redimensionner avec le coin inférieur droit. La vue montre la source sur un plan tangent pendant le geste. Le point UV suit la cible. Le composite exact se met à jour au relâchement après calcul des occultations et protections. L’aperçu transitoire peut diverger sur les courbures. Le calcul complet ne se fait pas à chaque mouvement.
4. Modifier la source avec les outils ODL. La vue mixte recalcule les projections dont l’empreinte a changé. Annuler et rétablir avec les commandes natives. Le recalcul dérivé n’ajoute aucune action à annuler. **Propriétés de projection** donne accès à la largeur, l’angle, la perspective CPU, OpenCL et aux commandes manuelles. Utiliser **DDS** pour la sortie protégée.
5. Le dessin reste éditable dans l’atelier. Les racines utilisées comme sources sont exclues une seule fois du composite Studio et de l’export DDS. Une source appartenant à une autre composition peut être instanciée avec un clone lié. Les autres objets visibles du projet restent des contributions normales.

## Proposition de schéma

L’archive ZIP conserve manifest.json, document.json et les ressources ODL. La sérialisation des objets, des styles, des groupes et des clones reste celle du produit. Le choix du numéro de schéma existant est inchangé. Pour éviter qu’un lecteur historique perde les relations, la présence de celles-ci active le marqueur expérimental `OpenDarkLivery.007B-preview` dans le champ format du manifeste. Le champ facultatif `studio007B` se trouve dans document.json et bénéficie du contrôle SHA-256 de ce document. Aucun JSON externe n’est nécessaire.

| Champs de la relation v1 | Rôle |
| --- | --- |
| version, id, document | Version de la relation, identifiant stable de projection et document propriétaire |
| source, cache, sourceHash, cacheHash | Référence vers l’objet ODL maître, image dérivée et empreintes de contrôle. Le cache conserve son identifiant au recalcul |
| vehicle, mesh, atlas, material, channel | Profil du véhicule, empreintes maillage et diffuse, matériau et canal TEXCOORD_0 |
| guard, mask | Identifiant du calque de protection embarqué et empreinte de la couverture géométrique du profil |
| hit | Position en mètres, normale de projection, coordonnées UV mesurées, nœud et triangle |
| width, height, angle, distance, perspective | Dimensions en mètres, rotation en degrés et paramètres de caméra. Le moteur 003B déduit le repère vertical depuis la direction et conserve les proportions de la source |

Le prototype relie des objets à la racine d’un calque. Pour un élément imbriqué, sélectionner le groupe ou un clone. Le masque qualifié est celui de la couverture du véhicule. Les masques graphiques de la source passent par le rendu ODL. L’édition d’un masque libre indépendant par projecteur reste à concevoir. La suppression d’une source encore référencée bloque la sauvegarde jusqu’au rétablissement de la source ou au retrait de la projection. Une suppression de cache retire sa relation de la sérialisation. Les scènes avec cache manquant ne font pas partie des cas de récupération testés.

### Compatibilité et migrations

- En l’absence de relations, la propriété est omise et le marqueur habituel est conservé. Aucune conversion automatique de V6. Le parcours de contrôle lit, réécrit en mémoire puis relit Oreca 07 AMS2 V6, Corvette Z06 LMU V3 et Peugeot 306 Maxi ACR V6. La Peugeot s’ouvre aussi dans l’atelier 2D.
- Un projet 007A reste une composition ODL avec calques. Aucune consultation implicite de son ancien profil. Une éventuelle migration devra vérifier les identifiants, les empreintes des modèles, l’orientation et les masques de chaque recette sur une copie, puis comparer les pixels avant validation.
- Avant adoption, décider du conteneur définitif, du refus explicite dans les anciens lecteurs et des règles de duplication, suppression et réparation. Tester sur une copie d’un corpus V6 et conserver une sortie de compatibilité explicitement demandée. Aucune version V7 imposée.
- Le fichier suffit pour transférer le graphe entre profils de cette candidate. Le rendu et le recalcul exigent toujours les modèles et les moteurs qualifiés de l’installation 007B. Les GLB ne sont pas redistribués dans chaque document.

## Architecture et isolement

Le contrôle abstrait StudioRenderer expose le positionnement et l’échange de messages. RenderProvider instancie l’adaptateur WebView2 Windows. Les commandes de l’atelier, le graphe et l’historique ne manipulent aucun contrôleur WebView2. Un autre fournisseur devra implémenter les mêmes messages de pose, impact, texture et manipulation. L’implémentation actuelle dépend de Windows et de ses bibliothèques natives. Aucun autre système n’a été qualifié.

La configuration Integration007B avec OdlIntegration007B=true réemploie les points de branchement Avalonia de 007A. Les branchements de sérialisation et d’adoption du document sont conditionnés au symbole 007B. Le moteur vectoriel, les calques, la bibliothèque, les palettes, les groupes, les clones et l’historique restent ceux d’ODL. Les gestes aboutissent aux commandes UndoableAction. Le calcul utilise les moteurs CPU/OpenMP, OpenCL et perspective du laboratoire 006B2, sa vue Three.js, ses profils et le traitement DDS de 007A.

Le répertoire de travail est `E:\OpenDarkLivery\Development\qualification\Integration007B`. Les sources se trouvent sous `C:\Dev\OpenDarkLivery\Integration\Studio007B` et dans les points de branchement conditionnels de Preparation/ODG-Reprise. Le laboratoire, la Release canonique et le raccourci Bureau restent indépendants. [Ressources et licences](RESSOURCES.md).

## Résultats

| Contrôle | Zhonghua | Formula K |
| --- | ---: | ---: |
| Surface et atlas | EXT_BODY, 1 024² | RT_Skin, 2 048² |
| Largeur avant et après essai de poignée | 1,550 → 1,759 m | 0,590 → 0,826 m |
| Rotation avant et après essai | 14 → 0,54° | 14 → −16,39° |
| Déplacement et annulation des trois gestes | validés | validés |
| Pixels modifiés hors empreinte du cache dans le DDS 007A | 194 | 35 |
| Même contrôle, DDS 007B | **0** | **0** |
| Pixels protégés modifiés | 0 | 0 |
| Différence CPU et OpenCL sur les mires | 0 | 0 |
| Transfert vers un profil vierge et modification de la source | validé | validé |

La recette ouvre l’interface Avalonia réelle et utilise une sélection ODL. Le dépôt est exercé par ses coordonnées dans la vue, les poignées par des événements de pointeur synthétiques. L’essai couvre les calculs, les pixels et les annulations. La capture physique de souris entre Avalonia et la zone Web reste à qualifier manuellement sur plusieurs écrans.

Le scénario de portabilité copie uniquement l’archive dans un autre dossier, la renomme et démarre un nouveau processus avec son propre profil. Les identifiants et le composite initial sont identiques, puis la couleur source modifie effectivement le rendu. Le contrôle complémentaire relit un groupe avec texte, son clone et deux relations. Une modification du texte change l’empreinte de la source projetée via le clone. [Zhonghua](file:///E:/OpenDarkLivery/Development/qualification/Integration007B/vierge-zhonghua/mesures.json) · [Formula K](file:///E:/OpenDarkLivery/Development/qualification/Integration007B/vierge-formula/mesures.json).

Le vérificateur compare les DDS décodés au DDS d’origine en dehors des texels non transparents du cache. Sur ces deux essais, les différences résiduelles de 007A disparaissent. Cette vérification concerne le niveau principal des deux textures.

[Banc principal](file:///E:/OpenDarkLivery/Development/qualification/Integration007B/tests/final007B.trx) · [Bibliothèque et palettes](file:///E:/OpenDarkLivery/Development/qualification/Integration007B/tests/controle-20261216-202028-complements.trx). Le premier passage sur 007B a donné 568 réussites. Les neuf cas supplémentaires concernent la bibliothèque et les palettes personnelles. Les tests conditionnels des jeux ne prouvent pas à eux seuls leur prise en charge exhaustive.

### Cinq verdicts

- **Technique** — prototype fonctionnel sur les deux profils. La validation définitive du schéma reste ouverte.
- **Géométrie** — points mesurés par intersection et coordonnées barycentriques sur les GLB qualifiés, canal 0 et couverture unique. Les exclusions 007A demeurent. La qualification des raccords et symétries sur l’ensemble des panneaux reste ouverte.
- **Matériaux** — cartes indépendantes et rendu PBR de référence conservés. Comparaison physique en jeu à poursuivre.
- **Direction artistique** — repères techniques uniquement. Aucun choix de livrée artistique engagé.
- **Simulateur** — nouveaux DDS non testés en jeu. Aucune installation dans le simulateur.

### Reproduction

Sur ce poste, [Construire.ps1](Construire.ps1) réutilise le laboratoire voisin et le cache SDK de la candidate. Exécuter séparément les options `-Tests`, `-Complements`, `-Recette`, `-Portabilite` et `-Verifier`. Cette dernière contrôle les preuves figées. [JSON v1](interventions-v1.json) · [CSV v1](interventions-v1.csv) de GLOBAL-AI-TIME-001. Intervention incomplète faute de deux bornes attestées, sans estimation ni télémétrie.
