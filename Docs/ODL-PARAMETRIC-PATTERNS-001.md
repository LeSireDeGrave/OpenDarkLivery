# V1-007 · Répétitions et motifs

**Candidate Windows x64 1.0.0-rc.2.local009 du 20 décembre 2026**, soumise à recette utilisateur. Certaines fonctions avancées restent partielles.

`C:\Dev\OpenDarkLivery\artifacts\V1-002\local009\OpenDarkLivery.Candidate.exe`

Compilation Release sans avertissement ni erreur. Le raccourci Bureau **OpenDarkLivery - Recette** a effectivement lancé cet exécutable avec le profil de qualification isolé. Le processus a terminé le parcours Studio avec le code 0. Icône officielle conservée. Empreintes SHA-256 de la DLL rc.1, du raccourci canonique et de la DLL local008 identiques aux références. Disposition, préférences et index locaux repris dans le dossier séparé. Aucun commit, push ni installation dans les simulateurs.

## Essai conseillé

- Sélectionner une forme fermée. Ouvrir **Créations → Répétitions et motifs**, également accessible par la barre d’outils et le menu contextuel. Choisir **Motif** puis une vignette. Régler la taille et la rotation. Choisir les couleurs du premier plan et du fond ou deux couleurs liées. **Appliquer** valide les réglages dans le document. Annuler les réglages recharge la sélection.
- Pour une série, choisir un maître déverrouillé puis **Ligne**, **Grille** ou **Cercle**. Le pas est mesuré entre origines en millimètres. La ligne peut être centrée, réglée par longueur ou orientée par la poignée du premier pas. Sur le cercle, régler le centre et le rayon en pointant dans l’atelier. Un tour complet exclut le point final redondant.
- Pour **Chemin**, sélectionner le maître puis le tracé. La distribution utilise les distances cumulées du guide aplati par le moteur de contours avec une tolérance de 0,015 mm. Le guide reste éditable et conserve sa visibilité de dessin. Les marges, le décalage latéral et l’inversion modifient la distribution.
- Pour retrouver un réglage, sélectionner la répétition dans les calques. Les options de la source, les transformations locales, le détachement et la conversion sont regroupés dans le panneau. Le motif personnel se retrouve dans la catégorie **Motifs** de la bibliothèque.

## Intégration

Extension de DynamicArrayShape, de la transformation affine, du contrôle de rendu partagé RepeatedSourceControl et des commandes d’historique. La source conserve ses objets. Les cellules ont une clé de position logique, par ligne et colonne dans la grille, par rang ailleurs. Le changement de famille repart sans exceptions locales. La graine détermine les variations de position, d’angle, de taille, d’opacité et de palette. L’aperçu indique le coût issu de DynamicArrayPolicy. Les séries dépassant le budget existant sont refusées avant création.

Les 23 vignettes utilisent des cellules vectorielles générées localement. Le dessin de la forme limite le remplissage. Les deux teintes du motif emploient les identifiants de LinkedInks. Une variation de palette d’instances utilise une copie des codes couleur. Les changements de paramètres passent à la composition Studio lors de la validation. Le moteur de protection UV existant continue de s’appliquer aux profils compatibles. Les finitions sont produites séparément de la texture couleur.

Le code commun d’ODG et d’ODV conserve son moteur de grille et de cercle. À reporter ultérieurement ensemble, après validation du propriétaire, les distributions supplémentaires, le modèle de cellule, le contrôle d’aperçu, les poignées, la copie portable et les tests d’historique. Aucun changement dans ces dépôts.

## Format

ODL V10 est sélectionné quand la scène contient une recette de motif dans le style ou une distribution étendue dans les paramètres de groupe. Le groupe conserve le maître et son identifiant. La distribution enregistre le mode, les pas, angles, échelles, décalages, opacités, palette, graine, exceptions locales et guide éventuel avec une polyligne de secours. La recette de remplissage enregistre le type, les dimensions, l’angle, le décalage, le poids et la couleur de fond. Les liaisons et les finitions restent dans les mécanismes du document. La lecture V6 à V9 conserve le choix de version antérieur en l’absence des nouvelles propriétés. Les anciennes candidates ne savent pas ouvrir V10. Préférer une copie pour la recette.

## Résultats ciblés

| Contrôle | Constat Windows |
| --- | --- |
| A et B | 8 occurrences en ligne, 40 en grille, 16 sur cercle puis sur Bézier. Graine reproduite sur clone. Déplacement du guide répercuté. |
| C | Chevrons, damier et points sur rectangle. Le PNG 2D contient les deux teintes du damier et un coin extérieur transparent. |
| D | Deux identifiants de couleur sur le damier, changement du premier. Finition métallisée sur la plaque, mate sur la bande. |
| E | Modification du maître, exclusion, restauration, détachement et projection miroir dynamique. |
| F | Enregistrement et relecture V10 du chemin avec clone et du motif. Ressources de bibliothèque relues. Insertion autonome du damier dans un autre document avec nouvelle identité et deux couleurs. Lecture de témoins V6, V7, V8 et V9. |
| G | 1 000 placements simples, création, emprise et parcours des matrices en 0,84 ms. Groupe forme et texte répété 200 fois, création et emprise en 5,75 ms. Mesures ponctuelles du calcul hors rendu. |
| H | Corvette C7 Stingray AC 2014 en vue partagée. Texture synchronisée en 410 ms lors du dernier essai. PNG 2 048 × 2 048 relu et couleurs comptées. DDS RGBA8 relu identique octet par octet à la composition protégée. SVG 2D généré et présence du motif vérifiée dans le XML. |
| I | Une annulation restaure les 40 occurrences après exclusion. Annulation du détachement, sauvegarde puis réouverture contrôlées. |

Le premier parcours a montré que les anciennes courbes Bézier devaient passer par un chemin cubique typé. La vérification de sauvegarde a ensuite détecté un changement de référence du guide lors d’un essai de bibliothèque sur l’objet vivant. Le test et le panneau passent maintenant par une capture détachée. Le contrôle des références persistées a aussi été ajusté pour les répétitions racines sans dépendance circulaire. Les parcours corrigés ont réussi. Les premiers échecs restent visibles dans le journal.

[Calculs et répétitions](../artifacts/V1-002/proof009/mot-array.json) · [Remplissage](../artifacts/V1-002/proof009/mot-fill.json) · [Studio et export](../artifacts/V1-002/proof009/mot-studio.json) · [Versions historiques](../artifacts/V1-002/proof009/mot-old.json) · [Journal](../artifacts/V1-002/proof009/progression.txt)

## Captures de la candidate

[Ligne](../artifacts/V1-002/proof009/ligne.png) · [Grille](../artifacts/V1-002/proof009/grille.png) · [Cercle](../artifacts/V1-002/proof009/cercle.png) · [Chemin](../artifacts/V1-002/proof009/chemin.png)

[Chevrons](../artifacts/V1-002/proof009/motif0.png) · [Damier](../artifacts/V1-002/proof009/motif1.png) · [Points](../artifacts/V1-002/proof009/motif2.png) · [Composition automobile](../artifacts/V1-002/proof009/automobile.png)

## Limites de la recette

- Les essais utilisent des fenêtres Windows réelles et des commandes internes automatisées. Les gestes physiques, les trois thèmes et les configurations DPI demandées restent à examiner. La composition automobile est un témoin technique.
- L’aperçu des répétitions représente les emprises des instances et échantillonne les grandes séries. La géométrie complète apparaît après application. La mise à jour Studio intervient à la validation. La couverture de page calcule les effectifs à la demande sans association permanente à une surface redimensionnée.
- Le confinement testé porte sur une forme fermée et la protection native du profil Studio. Pas de nouveau sélecteur universel de masque externe. Les trous complexes, les autres profils UV, les variantes d’équipe et les cartes techniques détaillées restent à qualifier. Aucune continuité automatique entre îlots UV.
- Les exceptions locales couvrent déplacement, masquage, restauration et détachement. Le masquage fait office d’exclusion. Pas d’éditeur de géométrie par instance liée. Le remplissage possède une finition par objet. Pour deux finitions différentes, utiliser deux supports. Les alternances de palette visent les aplats vectoriels. Pas de recoloration automatique des bitmaps.
- Les occurrences utilisent les contrôles du maître. Les gros calculs de placement restent synchrones, avec le budget du moteur existant. Pas de nouvelle élimination hors champ ni d’annulation en cours de calcul pour toutes les opérations. Les aperçus, les exports vectoriels et les commandes de bibliothèque autres que celles du tableau ne bénéficient pas d’une qualification exhaustive.
- Périmètre Studio de 1 véhicule concerné, 1 testé, 1 réussite, 0 échec final, 0 bloqué. AC 2014 compte ce témoin. LMU, AMS2, AC EVO, AC Rally, Project Motor Racing et modèles personnels comptent chacun zéro modèle testé pour ce lot. Atelier 2D sans véhicule vérifié séparément. Zéro lancement en jeu. Pas de campagne globale, de modification des jeux ni de revendication de qualification générale.

Suivi GLOBAL-AI-TIME-001 en [JSON v1](../artifacts/V1-002/proof009/ai-time-v1.json) et [CSV v1](../artifacts/V1-002/proof009/ai-time-v1.csv). Début attesté et fin non encore disponible. Aucune estimation de durée ou de coût.
