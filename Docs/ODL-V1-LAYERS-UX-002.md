# ODL-V1-LAYERS-UX-002 — local014

**GO installation — recette utilisateur en attente.** Candidate privée installée le 20 décembre 2026 à 22 h 50 et ouverte par le raccourci officiel. Avalonia 12.2.2 et les 777 dossiers automobiles vérifiés. local013 reste installée et un raccourci Retour local013 est fourni dans le dossier local014.

## Réorganisation

Le glisser-déposer natif Avalonia est relié au panneau Calques. Les objets sélectionnés sont déplacés en un seul geste entre calques et groupes, ou réordonnés dans leur conteneur. Les calques et groupes constituent des blocs déplaçables entre niveaux. Les repères haut/bas, la surbrillance intérieure, la carte d'aperçu avec les noms, l'ouverture après survol et le défilement aux bords accompagnent le geste. Les refus identifient les ressources protégées, les verrous, les cycles et les restrictions de groupes paramétriques. Les commandes contextuelles réutilisent les mêmes transferts et permettent également de modifier l'empilement.

Les objets natifs, identifiants, ressources, styles et liens sont conservés. Une sortie ou entrée dans un groupe d'objets affine recalcule la transformation locale en préservant la transformation visuelle. Les propriétés de composition et les liens des masques de groupes suivent les chemins réorganisés. La liste des calques fixe l'ordre de composition. La modification et la restauration de la sélection sont regroupées dans l'historique, avec notification et rafraîchissement du document utilisé pour le rendu et les exports. Le calque destinataire devient actif lorsqu'il accepte la création. Les libellés de création, infobulles, commandes contextuelles et indications de dépôt sont disponibles dans les dix langues existantes.

L'archive conserve aussi la position des groupes vides intercalés entre des éléments non vides, par une propriété optionnelle BrowserFolderSlots. local014 ouvre les archives précédentes. La lecture stricte de local013 ne connaît pas cette nouvelle propriété lorsqu'elle est présente dans une archive créée par local014. Le retour à local013 permet de reprendre les projets enregistrés précédemment sous cette version.

## Contrôles de cette candidate

| Contrôle | Résultat |
| --- | --- |
| A | Rectangle et image déplacés depuis et vers un groupe affine ; identité, style, pixels, transformation mondiale, clone lié, sélection et calque actif conservés ; verrou contrôlé. |
| B | Sélection multiple, réorganisation et déplacement de calques et groupes imbriqués dans les deux sens, refus d'un cycle, Undo/Redo et réorganisation d'un groupe vide. |
| C | Sauvegarde ODL et réouverture ; ordre d'un groupe vide intercalé, chemins de composition et identité des objets ; égalité des pixels du rendu de travail et du rendu exportable utilisé par Studio. |

Trois contrôles réussis, avec corrections ciblées pendant la recette : collision d'une clé de traduction et validation de la persistance des groupes vides. Compilation Release finale sans erreur, 24 avertissements historiques du projet Studio3D et des tests (aucun avertissement de la candidate). Dernière exécution des trois contrôles en 2 s. Les campagnes antérieures restent acquises.

## Recette utilisateur

Saisir les lignes à la souris pour tester les trois zones de dépôt, le maintien d'une sélection multiple, le développement au survol, le défilement, l'aperçu et le rafraîchissement dans un atelier réel 2D/3D. Le contrôle automatisé C porte sur la texture partagée ; le geste natif souris Windows et la synchronisation visuelle du GPU restent à valider en recette utilisateur. Les corrections LMU de local013 sont reprises. Aucun commit ni push.
