# Catalogue automobile OpenDarkLivery

Le catalogue actif couvre six simulateurs depuis l’intégration de Project Motor Racing. Cinq catalogues embarqués complètent l’inventaire dynamique d’Assetto Corsa (2014).

**ODL-PERIMETRE-V1-002 · 12 décembre 2026.** Les quatre catalogues embarqués actifs sont complétés par l’inventaire dynamique d’Assetto Corsa (2014). Les chiffres embarqués ci-dessous proviennent du relevé du 25 novembre. Les qualifications ultérieures figurent au [registre fonctionnel](REGISTRE-FONCTIONNEL.md). Une variante publiée pour une autre classe ou spécification peut avoir sa propre entrée.

| Jeu | Catégories | Entrées | Référence | Exports natifs qualifiés véhicule par véhicule |
| --- | ---: | ---: | --- | ---: |
| Automobilista 2 | 102 | 265 | Index et fiches publiques, notes jusqu’à 1.6.9.96 | 1 |
| Le Mans Ultimate | 5 | 35 | Catalogue WEC et ELMS, version 1.4.2 | 1 |
| Assetto Corsa EVO | 2 | 73 | Early Access 0.9, groupes ROAD et RACING | 0 |
| Assetto Corsa Rally | 10 | 20 | Early Access 0.7, groupes et spécifications publiés | 1 |
| Assetto Corsa (2014) | 3 | 295 | Inventaire local du 12 décembre, build 14923034 | Mazda MX5 Cup |
| Project Motor Racing | 3 | 4 | Porsche Cup, BMW M4 GT3 EVO et deux profils AusV8 avec guides GIANTS 2.4. | Porsche Cup, validation déclarée du propriétaire · [périmètre PMR et qualification Porsche](ODL-PMR-ASSISTANT-INSTALLATION-001B.md) |

**Assetto Corsa (2014)** détecte les bibliothèques Steam et les modèles installés sous `content/cars`. Sur 297 dossiers, 295 comportaient un fichier de modèle distinct du collider et un dossier de livrées. ODL a classé 88 entrées officielles de base, 97 entrées avec déclaration de DLC et 110 mods ou autres véhicules locaux. Ces indices ne prouvent ni la provenance d’une modification ni le droit d’accès au contenu. La commande **Actualiser les voitures** relit l’installation.

Les dossiers du SDK et les ressources locales fournissent des gabarits candidats pour 147 modèles. Vérifier le filaire, le modèle et la carrosserie avant export. Le nom `Skin_00.dds` peut être partagé par plusieurs voitures. Les miniatures et les gabarits du jeu restent sur la machine. Voir les [parcours de création et de réception](ODL-IMPORT-LIVREE-RECUE-001.md#assetto-corsa-2014).

**Hors sélection.** iRacing conserve sept catégories et 187 entrées en attendant l’acquisition du simulateur. LibreCorsa reste dans l’historique. RaceRoom et RENNSPORT sont suspendus faute de procédure d’import personnel établie. [Conditions de reprise](FEUILLE-DE-ROUTE.md).

- **AMS2.** Les 102 fiches et leurs nombres correspondent à l’index public. GT3 Gen2 compte 8 voitures. Le DDS BODY et les slots qualifiés concernent la Mercedes-AMG GT3 Evo. Les identifiants internes et les droits de contenu de l’installation locale demandent une vérification distincte. [Index AMS2](https://automobilista.gg/classes) · [GT3 Gen2](https://automobilista.gg/classes/gt3-gen2) · [Notes Reiza 1.6.9.96](https://forum.reizastudios.com/threads/automobilista-2-v1-6-9-95-released-updated-to-v1-6-9-96.36667/)
- **LMU.** Les cinq classes comprennent quatre LMP3 publiées et la spécification ORECA 07 ELMS. ADESS AD25 suit le nom des notes de sortie et du BoP. Le parcours TGA a été qualifié sur la Corvette Z06 LMGT3.R. Les autres modèles nécessitent leurs guides, protections et cartes de matériaux propres. Les livrées par saison ne sont pas recensées. [Catalogue LMU](https://lemansultimate.com/cars/) · [Contenu ELMS](https://guide.lemansultimate.com/hc/en-gb/articles/13210587620495-European-Le-Mans-Series-Content) · [Sortie WEC 2026 et AD25](https://lemansultimate.com/le-mans-ultimate-gets-2026-season-update-and-free-content-ahead-of-24-hours-le-mans/) · [Version 1.4.2](https://guide.lemansultimate.com/hc/en-gb/articles/17713037697807-V1-4-2-Update-1-4-Patch-2)
- **EVO.** Les groupes publics ROAD et RACING incluent les véhicules de la 0.9. Les deux illustrations portant le même intitulé Toyota AE86 renvoient à une fiche. La version Tuned a sa propre fiche. ODL permet toujours de produire le PNG intermédiaire. La destination native reste à qualifier. [Catalogue EVO](https://assettocorsa.gg/assetto-corsa-evo/) · [Early Access 0.9](https://assettocorsa.gg/assetto-corsa-evo-early-access-09-out-now/)
- **Rally.** Les 20 entrées comprennent les deux Delta S4 de la 0.7. « Spéciale » est un regroupement ODL pour l’Italtecnica. Le profil DDS reconnaît les 20 identifiants locaux. La qualification complète en jeu concerne la Peugeot 306 Maxi Kit Car. [Catalogue Rally](https://assettocorsa.gg/assetto-corsa-rally/) · [Early Access 0.7](https://assettocorsa.gg/assetto-corsa-rally-ea-07-out-now/)
- **iRacing.** Les sept divisions et les conditions d’abonnement proviennent du catalogue public. Couverture incomplète des classes sportives internes et des noms de dossier paint. Le profil TGA reste conditionné au guide, à l’identifiant client et, pour l’installation, au dossier paint exact. [Catalogue iRacing](https://www.iracing.com/cars/) · [Patch 2026.11.02.01](https://support.iracing.com/support/solutions/articles/31000179983-2026-season-4-patch-2-release-notes-2026-11-02-01-)

## Mise à jour des relevés

Les six fichiers JSON (dont iRacing, suspendu) dans `Preparation/ODG-Reprise/Resources/VehicleCatalog` suivent le schéma 1. Conserver `game`, les identifiants de classe et de véhicule des entrées existantes, puis actualiser la source, la version et la date. `nativeId` est réservé aux identifiants techniques effectivement connus. Les coordonnées des gabarits et les associations d’OBJ importés proviennent du gestionnaire de ressources local.

Les champs facultatifs restent absents quand la source ne permet pas de les confirmer. Une vignette éventuelle vient du catalogue local de l’utilisateur. Les relevés embarqués contiennent des noms, des identifiants et des liens.
