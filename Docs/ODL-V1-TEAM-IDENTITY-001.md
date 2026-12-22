# ODL-V1-TEAM-IDENTITY-001 · local028

Intervention du 22 décembre 2026 sur PC Gaming. Base local027-fix1, commit `38cd5e1ff1066890449f41957abf55d54d83eab6`. Release 1.0.0-rc.2.local028, Avalonia 12.2.2, zéro erreur et zéro avertissement. SHA-256 de la DLL installée contrôlé après déplacement.

`DDAD93FD6895972EC11631EF0C70597239495BA6D0DBB88721EF481D9C47DD62`

## Réalisation

Le gestionnaire Variantes d’équipe conserve LiveryProject, LiveryVariant, VariantChange, les compositions, l’historique, les calques propres et le moteur de projection. Les modes individuel, rallye et endurance utilisent la même fiche d’équipage facultative. Le numéro de voiture est indépendant du numéro favori. L’identité de la livrée peut reprendre explicitement équipe et numéro de la variante active ou, à défaut, de la première variante.

La bibliothèque personnelle stocke pilotes et équipes dans equipages-v1.json. Recherche, édition par le nom, duplication, suppression confirmée, import par identifiant avec priorité aux fiches locales et export vers un nouveau fichier. Une livrée conserve ses propres données. Utiliser ou Actualiser copie la fiche choisie. Les modifications de bibliothèque sont indépendantes du bouton Annuler du projet.

Propriétés > Texte permet d’insérer ou de remplacer une sélection. Les anciens champs pilote, numero, pays, sponsor et categorie restent pris en charge. Les champs individuels sont indexables, par exemple `{prenom_3}`. Les noms peuvent rester libres, être ajustés proportionnellement ou contrôlés en largeur fixe. Le préflight signale les valeurs nécessaires manquantes et les dépassements fixes. Les drapeaux utilisent ImageShape, le rendu des variantes et la sérialisation ODL. Les champs optionnels absents reprennent les valeurs historiques du projet. Les sorties conservent les encodeurs existants et un suffixe unique.

## Trois scénarios sur copies indépendantes

| Projet | Contrôle effectué | Résultat |
|---|---|---|
| ACR · Audi Quattro Gr.4, Mouton & Pons | Deux membres FR et IT, numéro commun de démonstration 68, substitution de nom, rendu différentiel avec et sans drapeaux, export, sauvegarde et réouverture | Réussi. Deux drapeaux retrouvés par lecture du DDS 4096 × 4096 |
| LMU · Mercedes-AMG LMGT3 | Copie de la récupération de session. Trois noms de longueurs différentes, inversion de l’ordre, comparaison des rendus, sauvegarde et réouverture | Réussi. Le glisser-déposer natif a placé Chloé Bernard en tête. Aucun export LMU demandé dans ce scénario |
| ACR · Peugeot 306 Maxi du catalogue | Maître, numéros 68 à 70, couleur propre à la deuxième variante, troisième dissociée, modification commune, sauvegarde et réouverture | Réussi. Le rendu des deux variantes liées change, celui de la troisième reste identique. Trois sorties distinctes vérifiées |

Le banc temporaire a utilisé l’application Windows et un profil isolé. Les gestes souris ont notamment couvert le champ pilote, l’ouverture et l’enregistrement d’une fiche, le remplacement de la sélection par Copilote et le déplacement d’un pilote. Les préparations, les comparaisons de rendu, la persistance et les appels successifs au traitement d’export groupé ont été automatisés. La sélection des dossiers par dialogue et le parcours complet en jeu ne sont pas qualifiés. Après correction des proportions et de l’alignement, les contrôles de rendu concernés et les quatre sorties ont été repris à partir des copies rouvertes.

## Limites et stockage

23 drapeaux géométriques intégrés, dessinés dans ODL. Pour les autres pays, un code à deux lettres et une image personnalisée ou l’option sans drapeau sont disponibles. Les PNG personnels sont limités à 1 024 px et 1 Mo. Le rendu personnalisé a été contrôlé en mémoire. La réouverture d’une fiche avec PNG personnalisé, les échanges JSON complets, les textes sur chemin et toutes les combinaisons de transformations restent sans preuve spécifique. Aucun verdict supplémentaire sur les six simulateurs ou les métadonnées natives.

Les trois originaux et leurs copies initiales avaient les mêmes empreintes avant installation. Les témoins local027, les 19 exports antérieurs et capture.py sont restés hors intervention. Les neuf jonctions existantes sont conservées. La dixième dessert local028 et donne accès aux 777 dossiers du parc partagé. Les copies, le banc et les artefacts temporaires local028 ont été supprimés. Captures conservées dans `E:\OpenDarkLivery\Development\local028\Captures` avec les noms Equipe.png, Rallye.png et Texte.png.

Le raccourci officiel lance local028 avec le profil partagé et l’icône existante. Fenêtre ouverte et réactive après nettoyage. local027-fix1 reste disponible en secours, avec la session Mercedes non enregistrée laissée ouverte.

ODG et ODV restent inchangés. Les champs dynamiques, la conservation de la sélection à l’insertion et l’ajustement proportionnel pourraient y être réutilisés. Aucun commit, push, tag ni déploiement HP OMEN.

GLOBAL-AI-TIME-001 reste incomplet faute de bornes d’intervention et de coût fournisseur attestés.

**GO INSTALLATION — RECETTE UTILISATEUR EN ATTENTE**
## ODL-V1-TEAM-IDENTITY-001B · local028-fix1 · 22 décembre 2026

**PC Gaming · 1.0.0-rc.2.local028-fix1 officielle · local028 en secours.** Sources locales de local028 conservées sur la base Git 38cd5e1. Release Avalonia 12.2.2, zéro erreur et zéro avertissement. Raccourci officiel ouvert, fenêtre réactive, profil partagé et icône conservés. Les dix jonctions antérieures restent en place. La nouvelle donne accès aux 777 dossiers existants. Empreinte SHA-256 vérifiée après installation.

`5E70BC1EB0F628E59CEF19D52B966C3707D49079CEEC0623E91DA5DC4A5C4571`

### Utilisation

Dans Propriétés → Texte, le titre et son icône occupent deux colonnes. Les six cartes utilisent la sélection de l’éditeur. Autres champs donne accès aux champs secondaires. Les lignes suivent les membres actifs et permettent d’insérer le nom ou le drapeau. Les trois modes de largeur partagent la même ligne.

Dans Variantes d’équipe → CSV, **Importer** copie les fiches dans equipages-v1.json. **Lier** retient une seule source externe, ses correspondances et les empreintes des dernières données acceptées. **Actualiser** relit à la demande. Vérifier montre les différences et les conflits avant confirmation globale ou abandon. Les conflits conservent les fiches locales. Un fichier absent laisse la copie locale disponible. Lier permet de retrouver la source et Retirer le lien garde les données. Le JSON d’échange exclut le chemin externe.

Pour le projet ouvert, choisir **Livrée maître · Générer ou actualiser les variantes**, sélectionner les équipages, préparer puis appliquer au projet. La copie des identités est volontaire. Les variantes dissociées sont exclues. Les compositions, écarts graphiques, images personnelles existantes et couleurs d’équipe sont préservés. L’export CSV crée un nouveau fichier pour les pilotes, une équipe, un ou plusieurs équipages ou toutes les variantes. Le JSON transporte les images.

### Format CSV ODL

[Modèle prêt à remplir](../Exemples/Equipages-ODL.csv). UTF-8 avec ou sans BOM, virgule ou point-virgule, guillemets doublés dans une valeur entre guillemets. Dans Calc ou Excel, importer les colonnes de numéros comme **texte** pour garder 07. Une ligne par membre. Pour des pilotes seuls, nom_affichage ou prenom ou nom ou pseudo suffit. Associer les intitulés externes via Correspondance des colonnes puis Vérifier.

- Garder pilote_id, equipe_id et equipage_id stables. ODL convertit les clés textuelles en GUID stables. Répéter equipage_id pour une même voiture, avec variante, numero_voiture, mode (individuel, rallye, endurance), equipe, equipe_court et categorie cohérents. Le numéro ne regroupe jamais les lignes. Indiquer ordre à partir de 1 et role (pilote ou copilote). Sans equipage_id, une voiture par pilote.
- Autres colonnes disponibles. initiales, pays, numero_favori, sponsor, sponsors_equipe, sponsor_voiture et drapeau (code, none ou personnel). Un PNG personnel absent est signalé. Les limites restent 1 024 px et 1 Mo.
- Sans identifiant, la réimportation identique est reconnue. Pour les homonymes ou une ligne modifiée sans clé fiable, préciser pilote_id dans la source. Une ligne invalide interrompt la préparation avant écriture. Les membres absents sont signalés et les fiches locales conservées. Aucun suivi permanent.

### Qualification ciblée

Trois contrôles sur des copies du témoin catalogue Q1 Rallye, sous profil isolé. Les préparations et les comparaisons ont utilisé les fonctions de la candidate. Les gestes Windows ont ciblé les contrôles de la fenêtre ouverte.

| Contrôle | Résultat et niveau de preuve |
|---|---|
| A · CSV et variantes | Réussi. Trois variantes liées, accents, séparateurs cités, 07, modification d’un pilote, composition conservée après réouverture, export et réimport sans doublon ni faux conflit, fichier déplacé et cache lisible. Deux équipages de même numéro restent distincts. Aperçu d’actualisation, abandon, sélection et préparation des trois variantes vérifiés dans la fenêtre. |
| B · JSON et PNG | Réussi. PNG transparent intégré, source supprimée, export et double import JSON, identifiants, relation équipe, priorité locale, sauvegarde et relecture ODL. Comparaison avec et sans drapeau et relecture d’une texture PNG de contrôle 512 × 512. Preuve réutilisée après les derniers changements de présentation CSV et de reprise des ressources, avec contrôle complémentaire de conservation du PNG à l’actualisation. |
| C · Texte | Réussi. Titre et panneau contrôlés dans la fenêtre. Clics Pilote sur sélection, Copilote au curseur, Drapeau, Ajuster, Fixe et Libre. Rendus différents au changement de copilote sur cercle inversé, centré avec décalage. Liaison, texte éditable, graisse et espacement conservés à la réouverture. La largeur utilise l’avance des glyphes le long du chemin. |

Limites de preuve. Les sélecteurs de fichiers, les applications tableur et toutes les transformations ou combinaisons d’effets n’ont pas été parcourus. Le texte sur chemin reste monoligne. La texture PNG de contrôle ne qualifie aucun encodeur spécifique au jeu. Les quatre sorties de local028 et les six simulateurs sont hors campagne. Captures dans `E:\OpenDarkLivery\Development\local028-fix1\Captures` (panel.png, preview.png, generation.png).

ODG et ODV restent inchangés. Leurs éditeurs TextContentEditor utilisent également la liaison bidirectionnelle. À reporter si les champs dynamiques y sont intégrés, la conservation de la sélection via des commandes sans prise de focus et la mesure de l’avance sur chemin pour l’ajustement proportionnel et les dépassements fixes.

Aucun commit, push, tag ou déploiement HP OMEN. GLOBAL-AI-TIME-001 incomplet faute de bornes attestées, sans estimation.

**GO INSTALLATION — RECETTE UTILISATEUR EN ATTENTE**
## local028-fix2 · sélection du texte UV · 22 décembre 2026

Sur copie isolée de la récupération Lancia Delta S4 Motörhead, le clic au centre de `{numero}{pilote}{equipe}` (352,41°, ombre et lueur) échouait sous fix1. La composition mesurait les copies de rendu. L’original ne disposait pas des contours des caractères. Même après mesure, le clic restait refusé car la vue avec effets ne possédait aucun contrôle individuel et seule la présence d’un remplissage autorisait cette situation.

Le canevas publie les mesures des originaux avec l’index de sélection et reconnaît les compositions avec effets. Pendant l’édition, le contrôle du texte actif reçoit la sélection et le curseur. La variante utilise le même contenu ajusté que son aperçu. L’ordre visuel, les verrouillages et la tolérance de 8 pixels du canevas restent les références. Les ombres et lueurs ne créent pas de rectangle cliquable. Aucun changement de format ODL, d’interface ou du moteur d’effets.

Une compilation Release 1.0.0-rc.2.local028-fix2, Avalonia 12.2.2, zéro erreur et zéro avertissement. SHA-256 `2A7F6764F52BA4A03C1E445D13A6890B45C8F94B3CF39B6AA3BB9DB2A237ED89`.

Contrôle ciblé avec événements de pointeur Avalonia dans une fenêtre Windows isolée. Clic et glisser dès la première pression réussis. La symétrie suit sa source sans modification de sa transformation. Positions et transformations des 914 autres objets de premier niveau inchangées. Texte substitué vérifié par le test de pointage de la variante. Texte avec contour, ordre avant-plan et fond, exclusion du guide UV, verrous global et de position, double et triple clic en édition réussis. Interlettres et extérieur contrôlés à 0,61, 1,23 et 2,46 pixels/mm sur un texte tourné redimensionné. Espace large et centre de courbe non capturés. Pas de campagne en jeu.

ODG et ODV utilisent également TextInkHitGeometry et ShapeHitTester. À reporter ensemble pour le texte droit, l’application de la transformation affine complète aux contours avant calcul de la distance et les jointures rondes de la tolérance. Pour le texte courbe, convertir le point en coordonnées natives pour l’édition et contrôler les verrous avant déplacement. La composition de livrée et la substitution par variante restent spécifiques à ODL. Aucun changement dans ODG ou ODV.
