# Fiche véhicule à compléter

**Identité** — Constructeur, modèle, année, variante de carrosserie, famille, simulateur et version du gabarit. Identifier l’atlas par chemin et empreinte si disponible. Distinguer une mise à jour du modèle d’une nouvelle édition de peinture.

**Brief** — Usage, angles prioritaires, distance de lecture, style ou combinaison de styles, signe principal, matières et éléments officiels imposés.

**Repère** — Indiquer largeur et hauteur de texture. En version 1 les coordonnées sont en pixels d’atlas décodé, origine en haut à gauche, x croissant vers la droite et y vers le bas. Définir gauche et droite depuis le siège, regard vers l’avant. Documenter séparément l’origine d’encodage du fichier ou le repère UV du logiciel 3D avant conversion.

| Rubrique à renseigner | Valeur ou observation attendue |
|---|---|
| Surfaces peintes et publicitaires | Pièce, face visible, réservations, champ libre, usage souhaité et angles d’occultation. |
| Coordonnées UV et exclusions | Points ou polygone ordonné, îlot si identifié, convention et référence au masque complet. |
| Prises, poignées et raccords | Pièce, empreinte visuelle, bord correspondant sur la pièce voisine et vue de contrôle. |
| Déformations | Damier de référence, orientation du test, rapport mesuré ou étirement observé. |
| Orientations et symétries | Sens de lecture vu de l’extérieur, axe local, relation gauche/droite et éventuel partage d’îlot. |
| Matériaux et protections | Région, finition du simulateur, source technique, bord protégé et version du masque. |

**Pour chaque observation** — Donner un identifiant unique dans la fiche, le thème, la zone, le constat, son état et ses preuves. `mesure` désigne une valeur lue ou comptée sur une ressource identifiée, `estime` une enveloppe ou interprétation appuyée par une observation et `non-qualifie` une donnée ouverte. Une mesure de pixels ne qualifie pas une distance en millimètres sur la carrosserie. Pour une inconnue, décrire la mesure manquante et omettre la coordonnée.

**Format d’échange** — Un enregistrement par observation permet à deux affirmations sur la même surface de porter des états différents. Utiliser un polygone simple ordonné, fermé implicitement, ou un lien vers la géométrie source. Les chemins sont relatifs à la fiche, les fragments JSON suivent JSON Pointer. Vérifier les bornes par rapport à l’atlas, les identifiants uniques et l’existence des références à la rédaction. La version 1 exige les douze thèmes, même si certains restent ouverts. Des thèmes et champs supplémentaires peuvent être ajoutés. Un changement incompatible de repère ou de sens demande une version majeure et un schéma distinct.

**Décisions** — Référencer les deux études, la décision artistique, la version réalisée et la grille des cinq verdicts. Conserver les preuves au plus près de leur projet d’origine. [Schéma JSON](vehicule.schema.json) · [Exemple renseigné](Porsche-RSR-19.json) · [Grille](Grille.md)
