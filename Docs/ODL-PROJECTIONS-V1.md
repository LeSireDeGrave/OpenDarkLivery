# OpenDarkLivery.Projections.v1

Le manifeste de l’archive ODL porte le marqueur OpenDarkLivery.Projections.v1 pour les projets du Studio intégré. Le schéma général, le stockage des objets et les empreintes des ressources restent ceux de l’archive ODL. Le lecteur de la RC accepte aussi les marques OpenDarkLivery.007B-preview et OpenDarkLivery.007C-preview. Les projets 2D ordinaires conservent leur chemin de lecture et d’écriture.

Dans document.json, livery identifie le véhicule et la session Studio, le GLB et son empreinte, l’atlas et le canal UV via le profil qualifié, ainsi que les calques du guide et des zones protégées. Le tableau studio007B garde le nom hérité pour assurer la lecture des premières candidates. Chaque relation au format version 1 référence un objet source et son image calculée.

| Champs | Signification |
| --- | --- |
| id, document, source, cache | Identifiants de relation, document, objet maître et image dérivée |
| vehicle, mesh, atlas, material, channel, mask, guard | Identité du véhicule et empreintes des ressources associées |
| hit | Position, direction, coordonnées UV, triangle et nœud visés |
| width, height, angle, distance, perspective | Dimensions et paramètres du projecteur |
| limits | Identifiants des formes d’inclusion et d’exclusion et ancrages UV de panneaux |
| sourceHash, limitHash, cacheHash | Empreintes du rendu source, du masque et de l’image dérivée |

Les textes, contours et clones liés restent des objets du document. Si un cache RGBA manque et que toutes ses références désignent uniquement les projections attendues, le lecteur peut le remplacer temporairement par une ressource transparente. Le Studio recalcule ce cache à partir de la source. Une source ou une ressource technique absente n’est pas régénérée par cette procédure. Les projets 3D peuvent être refusés explicitement par les lecteurs qui ignorent la marque. La conservation du document original permet de revenir à une version antérieure.

L’implémentation se trouve dans Core/Persistence/OdlArchive.cs, Core/Persistence/OdlGraphMapper.cs et StudioProduct. Les tests de portabilité contrôlent l’identité des projections et le SHA-256 des DDS lors du passage de 007C au marqueur stable.
