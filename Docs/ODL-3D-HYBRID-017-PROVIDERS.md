# Simulator Model Provider

| Simulateur et outil | Entrée documentée | Format et droits confirmés |
|---|---|---|
| Assetto Corsa EVO, ACE Livery Tool | Installation Steam locale, cache `%LOCALAPPDATA%\ace-livery-tool\cars` et lecture des voitures du garage | Le format `.acelivery` est le projet de l’outil. Le SDK EVO et les livrées personnalisées constituent les interfaces officielles repérées. La documentation consultée ne fournit pas d’API d’export des véhicules commerciaux pour ODL. [ACE Livery Tool](https://github.com/agastal/AceLiveryTool-Release) · [Conditions officielles du SDK EVO](https://store.steampowered.com/eula/4813350_eula_0) |
| Assetto Corsa Rally, ACR Livery Tool | Installation Steam locale, cache `%LOCALAPPDATA%\acr-livery-tool\cars`, bibliothèque de décompression mentionnée par l’auteur | Le format `.acrlivery` est le projet de l’outil. La mise à jour 0.6 documente les livrées et renvoie vers un guide dans les dossiers du jeu. L’export des maillages et la réutilisation de leur atlas restent à faire autoriser. [ACR Livery Tool](https://github.com/agastal/AcrLiveryTool-Release) · [Annonce officielle 0.6](https://assettocorsa.gg/assetto-corsa-rally-ea-06-out-now/) |
| Automobilista 2, Gonky Car Studio | Installation locale AMS2. Le produit affiche des véhicules du jeu et des mods | Reiza documente les DDS, gabarits et XML de remplacement. L’outil publie un parcours orienté livrées. Aucune documentation d’un format d’échange de maillage d’origine autorisé pour ODL n’a été identifiée. [Gonky Car Studio](https://gonkyracing.com/fr/car-studio) · [Documentation des gabarits Reiza](https://forum.reizastudios.com/threads/ams2-user-livery-overrides.14819/) |

## Demandes prêtes à envoyer

- **Kunos Simulazioni et 505 Games** · Assetto Corsa EVO. Demander si le SDK peut fournir un export de coque et de vitrages pour un véhicule commercial, avec matériau de peinture, canal UV et référence du gabarit correspondant.
- **505 Games et Supernova Games Studios** · Assetto Corsa Rally. Demander si un export d’aperçu ou un fournisseur de ressources documenté peut compléter le guide de livrée 0.6.
- **Reiza Studios** · Automobilista 2. Demander si les gabarits officiels peuvent être associés à un maillage d’aperçu sous licence, à un SDK ou à une interface locale autorisée. Inclure les règles distinctes applicables aux mods.

Texte commun proposé pour ces trois demandes, en identifiant le jeu et l’interface dans l’objet.

> OpenDarkLivery is a GPLv3 livery editor. We would like to preview liveries using the original vehicle shape and official paint UV layout. Is there a documented API, SDK export, or preview asset that your team authorizes for this use?
>
> Could you provide one vehicle sample, its stable identifier, unit and axis conventions, the paint material and UV channel, and the matching template revision? A glTF or GLB preview would suit our workflow. We can also use an interface that keeps the mesh within the local game installation.
>
> Please specify separately whether we may read the asset locally, store a local derived copy, embed it in an ODL project, and share or redistribute it. We would also welcome any attribution, trademark, vehicle-manufacturer, or access conditions. We only need the vehicle surfaces and paint UVs for preview and layout.

Les demandes n’ont pas été envoyées. Le parcours testé reste Model Finder, import d’un actif autorisé puis UV Match avec un atlas aligné. Les cinq adaptateurs existants restent opérationnels sans fournisseur propriétaire.
