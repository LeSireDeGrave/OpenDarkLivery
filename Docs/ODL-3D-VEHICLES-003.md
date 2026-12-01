# ODL-3D-VEHICLES-003 · Adaptation native des UV

1. Ouvrir une livrée et son gabarit officiel, puis choisir **Associer un modèle 3D** dans **Ressources et aperçu 3D**.
2. Choisir le matériau de carrosserie et la carte UV source, confirmer les droits d’usage et ouvrir **Adapter les UV au gabarit**.
3. Sélectionner un îlot. Placer trois paires de repères sur des détails correspondants. La molette permet de zoomer et le clic droit de déplacer l’atlas. L’accrochage aux sommets source est facultatif. Un quatrième repère, et les suivants, mesurent un écart indépendant en pixels.
4. Projeter la grille de contrôle. Les contours calculés se superposent au guide et la texture de contrôle s’affiche sur le modèle. Vérifier les inversions, le rapport de déformation, les coutures et les zones UV partagées. Une couture peut constituer une séparation voulue dans le gabarit.
5. Valider le contrôle de tous les îlots et enregistrer dans la bibliothèque. ODL incorpore le modèle adapté au projet et propose la vue mixte. L’association se réutilise pour le même véhicule et le même atlas.

Le calcul applique une transformation affine par îlot. Le GLB reçoit un nouveau canal UV et conserve les canaux d’origine et les associations de matériaux. Si un sommet indexé doit recevoir des UV différents, ODL sépare les groupes de triangles au niveau de la couture en réutilisant les buffers géométriques. Le gabarit sert de référence en lecture seule. La surface doit déjà disposer d’UV exploitables. Un écart local que l’affine ne résout pas se repère sur la grille et demande un dépliage source plus compatible.

## Partager la préparation

Une recette `.odluvmatch` contient les repères et les empreintes du modèle et du guide. Elle peut être transmise séparément des ressources propriétaires. Pour la reproduire, le destinataire ouvre sa copie autorisée du modèle et le même gabarit, choisit le matériau et le canal UV indiqués, puis importe la recette depuis l’outil d’adaptation. ODL recalcule la projection et permet de refaire le contrôle avant l’enregistrement.

## Porsche 911 RSR-19 GTE

Le PSD LMU `Template_GTE_PorscheRSR.psd` de la variante `Porsche_911RSR-19_2023` est disponible. La qualification de cette voiture exige un maillage extérieur de provenance vérifiable, les droits d’usage dans ODL et une correspondance démontrable des surfaces peintes. Les caractéristiques et photos Porsche permettent de vérifier la variante. Les pages de modèles tiers apportent des pistes d’approvisionnement et leurs conditions propres.

Le candidat Sketchfab de Keijibi affiche une licence CC Attribution. L’API de téléchargement requiert une authentification, et la fiche publique ne documente pas la provenance du maillage ni sa correspondance LMU. Les fiches commerciales TurboSquid et CGTrader consultées mentionnent des conditions éditoriales. Une autorisation adaptée ou un export approuvé de Studio 397 reste nécessaire pour qualifier et déployer la Porsche.

[Référence Porsche 2019](https://newsroom.porsche.com/en/2019/motorsports/porsche-911-rsr-2019-model-year-redesign-fia-wec-imsa-18064.html) · [Guide officiel LMU](https://guide.lemansultimate.com/hc/en-gb/articles/13211180344719-How-to-Create-Upload-and-Manage-custom-liveries-in-Le-Mans-Ultimate) · [Candidat Sketchfab](https://sketchfab.com/3d-models/porsche-911-rsr-gte-2020-8ed2267ab5a745f695e4ea9bf0272712) · [Fiche TurboSquid](https://www.turbosquid.com/3d-models/3d-porsche-911-rsr-2019-gt3-gtlm-2014928) · [Support Studio 397](https://guide.lemansultimate.com/hc/en-gb/requests/new)
