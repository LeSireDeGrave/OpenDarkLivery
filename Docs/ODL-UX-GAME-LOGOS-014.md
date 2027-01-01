# Logos dans la sélection des jeux

Dans **Créer une livrée → Logos locaux…**, choisissez un jeu et associez un PNG avec un fond transparent. Affectez une version à **Clair**, puis une version à **Sombre et Sport**. En mode **Système**, ODL suit l'apparence de Windows.

ODL conserve le PNG d’origine dans le sous-dossier `game-logos` du profil local. Les images acceptées ont au plus 4 096 pixels par côté et pèsent au plus 8 Mio. Les marges complètement transparentes sont écartées à l’affichage pour centrer le logo. Chaque carte affiche le nom du jeu si aucun PNG utilisable n’est associé au thème actif.

## Sources éditeur et redistribution

| Jeu | Version pour fond clair | Version pour fond sombre | Redistribution avec ODL |
| --- | --- | --- | --- |
| Le Mans Ultimate | [PNG de la bibliothèque Steam](https://cdn.cloudflare.steamstatic.com/steam/apps/2399420/logo.png) | [SVG publié sur le site du jeu](https://lemansultimate.com/wp-content/uploads/2024/02/LeMans-Logo.svg) | Autorisation non établie. [Conditions Motorsport Games](https://motorsportgames.com/terms-conditions/) |
| Automobilista 2 | [PNG du site de Reiza](https://www.automobilista.gg/assets/clients/automobilista/main_logo-5d6c5a9c419841b4e45d2a9294ac38b50a6dfcaf5fdcbb763f069b95085d2bdd.png) | Même PNG de Reiza | Permission écrite requise. [Conditions Reiza](https://www.automobilista.gg/terms_and_conditions) |
| Assetto Corsa EVO | [SVG Kunos avec lettrage sombre](https://assettocorsa.gg/wp-content/uploads/ACEVO-logo-slim-b.svg) | [SVG Kunos avec lettrage clair](https://assettocorsa.gg/wp-content/uploads/ACEVO-logo-slim.svg) | Autorisation non établie. |
| Assetto Corsa Rally | [SVG Kunos avec lettrage sombre](https://assettocorsa.gg/wp-content/uploads/ACRally-logo-b.svg) | [SVG Kunos avec lettrage clair](https://assettocorsa.gg/wp-content/uploads/ACRally-logo.svg) | Autorisation non établie. |
| Assetto Corsa (2014) | Cache de la bibliothèque Steam, application 244210, `logo.png` | Même PNG sur fond clair | Ressource locale, redistribution exclue de la candidate publique. |
| Project Motor Racing | Cache de la bibliothèque Steam, application 299970, `logo.png` | Même PNG sur fond sombre | Ressource locale, redistribution exclue de la candidate publique. |
| iRacing | PNG horizontal couleur, lettrage bleu | PNG horizontal couleur, lettrage blanc | Permission écrite requise pour la redistribution. [Kit de marque iRacing](https://www.iracing.com/resources/logos/) · [Conditions d’utilisation du logo](https://support.iracing.com/support/solutions/articles/31000133510-can-i-use-iracing-logos-) |

Les SVG d’origine sont conservés localement. Pour les afficher dans ODL, leurs copies PNG sont rendues à 1 400 pixels de large avec canal alpha en conservant les couleurs et les proportions de la page SVG. Les PNG fournis directement par les éditeurs sont copiés à l’identique.

Les deux PNG de la [bibliothèque Steam](https://partner.steamgames.com/doc/store/assets/libraryassets) proviennent du poste de recette. Aucune autorisation de redistribution de ces marques n'est présumée à partir des [conditions Steam](https://store.steampowered.com/subscriber_agreement/). La distribution publique utilise les noms des jeux. Les logos locaux sont exclus du dépôt Git.
