# ODL-V1-LAYERS-BLEND-001 et ODL-V1-EXPORT-LMU-001 — local013

**GO installation — recette utilisateur en attente.** Candidate privée installée le 20 décembre 2026 à 22 h 09. Compilation Release finale de 10,76 s, zéro erreur et zéro avertissement. Lancement par le raccourci officiel confirmé. Avalonia 12.2.2, les 777 dossiers automobiles et local012 préservés. Le raccourci de retour est conservé dans le dossier d’installation local013.

## Calques et composition

Le panneau permet de créer les types de calques, organiser les groupes imbriqués, déplacer les sélections et appliquer les réglages de composition. La couleur unie couvre le canvas sous les décorations. Le double-clic sur un calque de fond constitué d’un rectangle uni couvrant la page ouvre sa palette.

Les seize modes de fusion utilisent les fonctions Skia existantes. RasterExportScene produit les surfaces temporaires des calques. LayerComposite les assemble par groupe et applique les modes de fusion, l’opacité et les masques. La composition est utilisée par la vue de création, la synchronisation Studio et les exports. Les surfaces intermédiaires sont calculées par tuiles pour limiter le pic d’allocation. Les objets éditables restent natifs.

Le panneau de propriétés propose un éditeur indépendant du masque. Il permet de peindre en gris, noir ou blanc, créer un dégradé, inverser, déplacer, tourner et redimensionner le masque. Le lien géométrique est calculé à partir du repère d’un objet visible de référence du calque ou groupe. La dissociation conserve le placement résultant. Undo/Redo et enregistrement des propriétés utilisent le format ODL existant. Les vignettes du calque et du masque sont disponibles dans l’arborescence.

## Export LMU

Les corrections déjà qualifiées en dossier isolé restent intégrées. Dans un projet LMU valide, le bouton Exporter vers LMU prépare les deux TGA RVB 24 bits non compressés, valide leurs dimensions et les couleurs de régions, puis remplace exclusivement customskin.tga et customskin_region.tga. Le mécanisme de restauration est conservé. Le jeu détecté est installé sous C:\Program Files (x86)\Steam\steamapps\common\Le Mans Ultimate. Aucun essai supplémentaire dans le dossier réel du jeu.

## Contrôles

Les 18 contrôles ciblés précédents restent acquis. Trois nouveaux contrôles techniques réussis portent sur le groupe imbriqué raster/vectoriel, le masque lié puis dissocié avec réouverture ODL et l’égalité des pixels de composition. Le troisième a été revérifié après modification du chemin 2D et comprend aussi le PNG encodé. Les contrôles précédents incluent la texture rectangulaire 4096 × 6144, la suppression d’un calque et le retour de la texture 3D, ainsi que le remplacement et la restauration LMU en dossier isolé.

La recette manuelle reste ouverte. Elle doit vérifier l’ergonomie du panneau, les vignettes, le pinceau et le dégradé de masque dans l’éditeur, les transformations du contenu lié (le lien suit le repère de référence), les décors multimatériaux et les cas volumineux avec plusieurs groupes actifs. L’égalité a été testée sur des petits rasters synthétiques. Le coût de composition sur les projets personnels complexes et la compatibilité effective en jeu restent à mesurer par recette. L’export LMU dans le showroom reste à valider par l’utilisateur.

Le projet Paul Bracq et le contrôle interactif automatisé ont été exclus de cette reprise sur décision utilisateur. Aucun commit ni push. Les exports GLOBAL-AI-TIME-001 se trouvent dans artifacts/layers-blend001.
