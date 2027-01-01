# ODL-V1-VEHICLE-MANAGER-001 et ODL-V1-INSTALL-FINALISATION-001

Livraison : 1.0.0-rc.2.vehiclemanager001, issue de consolidation002, installée le 23 décembre 2026.

## Gestionnaire du parc

L’entrée Véhicules ouvre le gestionnaire. Recherche et filtres par simulateur, marque, catégorie et ressources ; fiche à onglets permanents Caractéristiques, Ressources et Associations ; actions de création visibles. La création depuis l’accueil est conservée. La création depuis une fiche présélectionne le véhicule. La création 3D réutilise le parcours existant lorsque le modèle est disponible.

Réutilisation de WorkshopCatalog, VehicleCatalog, StudioRegistry, PersonalModel, UvLibrary et des assistants existants. Aucun stockage automobile supplémentaire. Les modifications de gabarit passent par le catalogue partagé et l’index UV ; une preuve d’association 3D dépendante devient à revérifier lorsque sa source change. Les ressources présentes ne sont pas présentées comme des compatibilités vérifiées.

777 dossiers automobiles conservés. Le premier affichage comptait 1346 références, dont 645 alias historiques visant exactement une source existante. Le gestionnaire réutilise désormais le même regroupement que la bibliothèque 3D : 701 références affichées. Ce chiffre additionne les références par simulateur et les modèles locaux ; il ne signifie pas 701 véhicules physiques uniques. Aucun dossier supprimé, aucune compatibilité intersimulateurs déduite d’un alias.

Trois scénarios graphiques réalisés :

1. Recherche Giulia et filtres EVO / Alfa Romeo / ROAD / gabarit présent : une référence obtenue. Thèmes Clair, Système et Sport examinés.
2. Fiche Giulia GTAm : guide validé, modification vers une copie PNG témoin dans le profil isolé, enregistrement et relecture depuis la fiche ; nouvelle référence également présente dans l’index UV.
3. Créer une livrée 2D depuis cette fiche : véhicule présélectionné, guide témoin repris, récapitulatif puis ouverture effective de l’atelier.

Les catalogues utilisateur et l’index UV utilisateur ont conservé leurs empreintes durant ces contrôles. Les associations personnelles 3D n’ont pas été modifiées pendant la qualification. Pas de campagne globale. Les fonctions générales couvrent les six simulateurs ; leur compatibilité en jeu et la création 3D de chaque véhicule n’ont pas été requalifiées.

## Finalisation de l’installation

L’installation AMS2 pouvait écrire les fichiers puis modifier le nom ou le slot documentaire avant de comparer la création à l’empreinte préparée. Cette modification légitime pouvait interrompre l’affichage du résultat. La vérification des fichiers intervient désormais avant ces mises à jour ; l’empreinte de suivi est actualisée ensuite.

Les six parcours utilisent une finalisation commune après transfert : étape Visualiser, confirmation et destination visibles. Une erreur de mémorisation locale ne réactive pas la commande d’installation. Les actions habituelles de visualisation et restauration sont conservées ; si la finalisation secondaire échoue, l’assistant conserve la confirmation et propose les options et sauvegardes. La page AMS2 terminée n’offre plus un simple Retour vers la même installation.

La comparaison du DDS natif body_72.dds, du DDS installé odl-body-53.dds et du guide UV montre que les couleurs indésirables proviennent de la livrée native conservée en bordure des zones repeintes. Le guide est monochrome ; aucune fuite de guide n’a été démontrée dans ce cas. Le projet de recette McLaren n’avait pas été enregistré et n’a donc pas pu être rejoué à l’identique.

L’assistant des zones de peinture propose un débord explicite, prévisualisé et confirmé, en réutilisant le padding UV. Une proposition issue du guide commence à 16 pixels ; un masque déjà confirmé commence à zéro extension supplémentaire. Les protections associées sont réappliquées. Le masque explicitement confirmé a priorité sur une ancienne couverture déduite de la peinture. Le réglage est accessible par Ajuster les bords de peinture lors de la préparation BC3, et le contrôle de masque existant reste disponible dans le parcours manuel. Aucun codec BC3 ni algorithme de compression n’a été modifié. Le rendu final des bordures reste à confirmer dans le showroom.

Contrôle ciblé du binaire final : 18 assertions réussies dans artifacts/install-finalisation-check/result.txt :

- 6 cas de finalisation commune avec erreur de journal simulée : réussite conservée, réinstallation masquée.
- 6 rendus synthétiques (un identifiant par simulateur) : peinture jaune conservée, guide rouge, matériaux bleus et référence verte exclus.
- 1 vérification sur le BODY natif McLaren et une décoration synthétique : en-tête et tous les blocs alpha BC3 conservés par le vérificateur existant.
- 5 rôles techniques exclus de la décoration.

Ces preuves vérifient le composant commun et la composition, pas six installations réelles dans les jeux. Aucune écriture dans un jeu pendant cette intervention. La réussite en showroom McLaren AMS2, slot 53, concerne la recette utilisateur de consolidation002 et reste une preuve distincte.

## Livraison et limites

Application : E:\OpenDarkLivery\Installations\1.0.0-rc.2.vehiclemanager001\Application

DLL SHA256 : 17AAFF0A2812499D0AC5AB30D108B77B5815E5C951FCE319D7925F475E04072F

Raccourci : C:\Users\frenc\Desktop\OpenDarkLivery.lnk, lancement réel vérifié, processus 2716, profil habituel E:\OpenDarkLivery\Installations\1.0.0-rc.1\Profil. Ancienne cible sauvegardée ; consolidation002 conservée. Les 777 dossiers sont réutilisés par jonction.

Compilation finale réussie : zéro erreur, zéro avertissement. Écart à la demande initiale d’une seule compilation : deux compilations réussies du gestionnaire avaient précédé le complément installation ; une tentative finale a échoué sur deux références au propriétaire de fenêtre, corrigées avant la compilation finale réussie. Une seule installation utilisateur finale. Le petit programme de contrôle charge le binaire final sans reconstruire ODL ; son avertissement de référence native ne concerne pas la compilation produit.

Acquis EVO (67 associations sur 73, six manquantes documentées dans ODL-V1-EVO-RESOURCES-001.md), logos, ressources originales et moteur BC3 conservés. Aucune modification des installations ODG/ODV ; les changements concernent les intégrations automobiles ODL, sans geste commun à reporter.

Aucun commit, push ou tag. STOP pour recette utilisateur.
