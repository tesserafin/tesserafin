# Plan implémentation refactor pipeline FFmpeg (préalable autodétection HWA)

Les premières sections décrivent les extractions implémentées sur les branches de consolidation.
Le diagnostic et le séquencement historiques sont conservés ensuite avec leurs anciennes références.

## Première extraction logicielle — consolidation, 2026-11-14

Cette tranche est construite sur `master` après la fusion du transcodage film (#411).
Elle extrait la composition des filtres logiciels et leurs expressions de redimensionnement ;
la sélection des codecs, les arguments de qualité/débit et l'exécution du processus restent aux
étages existants. Elle ne clôt pas l'étape 5 de #129.

- `EncodingHelper.CaptureSoftwarePipeline` résout une fois les capacités, le format de surface,
  la géométrie demandée, le désentrelacement, les valeurs de tone mapping et les sous-titres.
- `SoftwarePipelinePlan` et `SoftwareScalingPlan` ne retiennent que des valeurs immuables. Les
  variantes texte/graphique des sous-titres sont exclusives. Les chemins/fonts ont déjà été
  résolus avant la capture ; le renderer ne consulte pas le disque.
- `SoftwarePipelineRenderer` compose les filtres, rend le scaling et le désentrelacement. Il
  ne lit ni `EncodingJobInfo`, ni `EncodingOptions`, ni `IMediaEncoder`, ni l'environnement.
  Ses sorties sont des tableaux immuables ; les assembleurs peuvent en faire leurs listes locales.
- Le parcours logiciel et les branches matérielles qui font du copy-back utilisent la même
  implémentation. Les entrées publiques `GetSwVidFilterChain`, `GetSwScaleFilter` et
  `GetSwDeinterlaceFilter` sont supprimées. Aucun forwarder ni flag de coexistence n'est ajouté.
- Le parcours Sessions SDR fusionné continue à produire sa requête d'encodage depuis le
  `PlaybackExecutionPlan` conservé (`EnginePlanEncodingRequest`). Ce snapshot de filtres
  constitue un détail de rendu ; il n'ajoute pas de décision de lecture.
- Le mapping, l'insertion FPS commune et la sérialisation finale `-vf` / `-filter_complex`
  restent dans l'assembleur actuel. Le `TranscodePlan` diagnostique existant reste diagnostique.

Le garde-fou d'architecture interdit les dépendances à la configuration, aux jobs et aux API
I/O dans ce renderer, vérifie l'immuabilité des paramètres et l'absence des anciennes entrées.
Les tests couvrent scaling, copy-back, Main10, tone mapping invariant, sous-titres et capture
indépendante des mutations ultérieures. Trois commandes FFmpeg réelles vérifient H.264,
pixel format et dimensions avec ffprobe. Les parcours Sessions sont vérifiés séparément en
intégration, avec FFmpeg, seek et nettoyage des jobs. Ces contrôles ne constituent pas une
validation matérielle ou une nouvelle acceptation HDR/3D.

Le retrait des trois méthodes est une rupture d'ABI autorisée par la politique pré-lancement.
La comparaison reste exécutée et ses différences restent visibles. Cette branche reprend,
à l'identique de #412, le mode explicite `ABI_ALLOW_BREAKING=1` dans le verdict CI : erreurs
d'outillage, artefacts manquants, manifeste invalide et zéro comparaison restent bloquants.

## Extraction NVIDIA/CUDA — consolidation, 2026-11-14

Cette tranche suit #417 et reste dans l'étape 5 de #129. Elle ne change pas le choix du codec,
du périphérique ou du parcours Sessions. `EncodingHelper` passe de 7 878 à 7 741 lignes.

- `RenderNvidiaFilterChain` reste un point de routage privé : si le pipeline CUDA n'est pas
  disponible, il utilise le renderer logiciel unique. Ce parcours logiciel est une décision
  d'exécution selon les capacités, pas une couche de compatibilité avec un ancien serveur.
- `CaptureNvidiaPipeline` résout une fois les surfaces d'entrée/sortie, les capacités, les
  dimensions après rotation, les paramètres de tone mapping et les filtres de sous-titres.
  Les fonctions partagées de géométrie et de formatage tone mapping restent partagées ;
  leurs résultats sont des chaînes immuables, sans callback vers le job ou les services.
- `NvidiaPipelineRenderer` possède l'ordre des filtres et les transferts mémoire/CUDA,
  le désentrelacement CUDA, la rotation et les graphes d'overlay. Les sous-titres texte en
  mémoire, texte sur source alpha CUDA et graphiques sont des variantes exclusives.
  Le scaling logiciel réutilise `SoftwarePipelineRenderer`, y compris le format 3D existant.
- Les entrées publiques `GetNvidiaVidFilterChain` et `GetNvidiaVidFiltersPrefered` sont
  supprimées, ainsi que la branche CUDA de `GetHwDeinterlaceFilter`. Aucun forwarder,
  flag ou second renderer n'est conservé. Le mapping, les FPS et la commande finale restent
  dans l'assembleur commun.

La matrice de 67 graphes a été enregistrée sur l'implémentation de #417 (`f402a38783`), avant
l'extraction, puis comparée par `GetVideoProcessingFilterParam`, le point d'entrée de production.
Elle couvre mémoire/CUDA, NVENC/logiciel/MJPEG, SDR/HDR, sous-titres SRT/ASS/PGS, rotation,
désentrelacement et capacités optionnelles absentes. Le fichier de référence est statique ;
les tests ne le régénèrent pas. D'autres contrôles vérifient la capture indépendante des
mutations du job, de la configuration et des capacités, les sorties immuables, et les mêmes
interdictions de services/I/O que pour le renderer logiciel.

Ces graphes caractérisent le rendu des commandes ; ils ne prouvent pas une exécution CUDA,
NVENC, HDR ou Dolby Vision sur matériel NVIDIA. La validation des sessions avec FFmpeg logiciel
reste distincte. Les autres backends et la sélection des encodeurs/décodeurs restent à extraire.

## Extraction VAAPI — consolidation, 2026-11-14

Cette tranche suit #418 et reste dans l'étape 5 de #129. `EncodingHelper` passe de 7 741 à
7 096 lignes. Elle ne change ni le choix du codec/périphérique, ni le contrat Sessions.

- `CaptureVaapiPipeline` sélectionne une seule variante immuable : logiciel/copy-back,
  Intel iHD, AMD Vulkan/DRM ou VAAPI limité. Elle capture l'identité/capacité du périphérique,
  les conditions de version/noyau, la géométrie après rotation, le tone mapping et les
  chemins de sous-titres. Le renderer ne possède aucun accès à ces sources mutables.
- `VaapiPipelineRenderer` compose les trois séquences main/subtitle/overlay, avec les
  transferts mémoire/VAAPI/OpenCL/Vulkan/DRM. Intel sélectionne un seul tone mapping VPP ou
  OpenCL ; AMD reçoit un import de surface déjà choisi ; le parcours limité garde ses
  transferts mémoire et son interop i965. Ces choix de capacités ne sont pas une couche
  de coexistence avec une ancienne API ou un ancien serveur.
- Les variantes de sous-titres texte mémoire, texte sur source alpha et graphiques sont
  exclusives. Les overlays Intel conservent leur préparation plafonnée à 1080 pixels et
  leur taille de sortie distincte. Les graphes AMD gardent l'ordre du désentrelacement
  après l'overlay lorsque la sortie est VAAPI.
- Le logiciel/copy-back réutilise `SoftwarePipelineRenderer` ; le renderer VAAPI ajoute
  l'upload après la composition effective, dans main ou overlay selon le cas. Les helpers
  partagés de géométrie, de formatage tone mapping et libplacebo restent partagés. Aucun
  générateur de graphe VAAPI ne reste dans `EncodingHelper`.
- `GetVaapiVidFilterChain`, `GetIntelVaapiFullVidFiltersPrefered`,
  `GetAmdVaapiFullVidFiltersPrefered` et `GetVaapiLimitedVidFiltersPrefered` sont supprimées.
  Il n'y a ni forwarder public ni flag de coexistence. Le désentrelacement VAAPI partagé
  reste utilisé par les chemins QSV ; cette extraction ne le duplique pas.

328 graphes statiques ont été enregistrés sur #418 (`1ccb0bbae7`) avant extraction, puis
comparés par le point d'entrée de production `GetVideoProcessingFilterParam`. La matrice
couvre quatre profils de périphérique, décodage mémoire/VAAPI, sorties VAAPI/logiciel/MJPEG,
SDR/HDR, SRT/ASS/PGS, rotation, FPS, VPP/OpenCL, modifiers DRM et capacités indisponibles.
Les contrôles de capture vérifient l'indépendance aux mutations ultérieures du job, de la
configuration et des capacités ; le garde-fou commun couvre les trois renderers.

Les tests de graphes ne prouvent pas une exécution GPU, HDR, Dolby Vision ou 3D. La validation
logicielle des sessions et les contrôles FFmpeg/ffprobe restent distincts. Les deux tests VAAPI
existants sur matériel réel sont conservés et restent ignorés en l'absence de périphérique.
QSV est extrait dans la tranche suivante ; AMF, VideoToolbox et RKMPP restent à extraire.
L'étape 5 n'est pas close.

Les deux hôtes d'intégration (standard et FFmpeg réel) vident les catalogues de plugins
installés par migration avant `host.Start()`. La tâche de mise à jour conserve son exécution,
avec zéro catalogue à interroger. Les tests qui visent un catalogue doivent fournir leur
fixture explicitement. Les assertions de lecture, d'accès et de contrat restent actives.


## Extraction QSV — consolidation, 2026-11-15

Cette tranche suit #419 et reste dans l'étape 5 de #129. `EncodingHelper` passe de 7 096 à
6 596 lignes. Les choix de lecture, de codec/périphérique et l'assemblage final restent aux
étages existants.

- `CaptureQsvPipeline` sélectionne le parcours natif VAAPI/Linux ou D3D11/Windows, ou le
  renderer logiciel partagé si les capacités requises manquent. Aucun ancien client/API
  n'est détecté. `CaptureQsvHardwarePipeline` fige les surfaces mémoire/QSV/VAAPI/D3D11,
  la géométrie, les capacités VPP et les sous-titres du parcours sélectionné.
- `QsvPipelinePlan` représente les variantes logiciel, VAAPI et D3D11, avec un tone mapping
  exclusif OpenCL, VPP VAAPI ou VPP Windows. Les valeurs procamp valides et le besoin d'une
  seconde passe Windows sont capturés ; leur formatage invariant et l'ordre des filtres
  sont rendus sans service, configuration ou API de plateforme.
- `QsvPipelineRenderer` partage la composition commune, mais garde les opérations VAAPI
  et D3D11 explicites : relais VPP `passthrough=0`, désentrelacement, rotation, transferts
  OpenCL, pools fixes de sous-titres QSV et mapping inverse avec le pool Linux supplémentaire.
  Les sous-titres texte mémoire, texte sur source alpha et graphiques sont des variantes
  exclusives. Le plafond de préparation des overlays reste distinct de la taille de sortie.
- Les entrées publiques `GetIntelVidFilterChain`, `GetIntelQsvDx11VidFiltersPrefered` et
  `GetIntelQsvVaapiVidFiltersPrefered` sont supprimées. Aucun forwarder, flag de coexistence
  ou second générateur n'est conservé. Le logiciel utilise `SoftwarePipelineRenderer` ;
  géométrie, formatage des filtres partagés et résolution des chemins restent à la capture.

La référence statique a été capturée sur #419 (`285809ebb6`) avant extraction : 234 graphes
VAAPI/D3D11, dont 117 réponses complètes du point d'entrée de production Linux. Elle couvre
les décodeurs mémoire/natif/QSV, sorties QSV/logiciel/MJPEG, SDR/HDR, SRT/ASS/PGS, rotation,
désentrelacement/FPS, VPP/OpenCL, procamp valide/hors limites, scaling vide et overlays 4K.
Les tests ne régénèrent jamais cette référence. Les tests de capture vérifient l'indépendance
aux mutations du job, des options et des capacités, y compris en culture `fr-BE`.

Les graphes D3D11 sont caractérisés depuis la méthode d'origine appelée avec des paramètres
explicites sur Linux : ils ne constituent pas une preuve de démarrage natif Windows. Cette
preuve et l'exécution sur GPU Intel réel restent ouvertes, comme l'acceptation HDR/Dolby Vision/3D.
Les tests logiciels FFmpeg/session sont distincts. Les autres renderers extraits gardent leurs
régressions ; AMF, VideoToolbox et RKMPP sont traités dans la tranche suivante. L'étape 5 n'est pas close.

## Extraction AMF, VideoToolbox et RKMPP — consolidation, 2026-11-15

Cette tranche suit #421, avec un commit par backend. Les séquences de filtres des sept
backends sont désormais composées dans leurs renderers purs : Software, Nvidia, Vaapi, Qsv,
Amf, VideoToolbox et Rkmpp. `EncodingHelper` passe de 6 596 à 6 097 lignes.

| Renderer | Paramètres figés à la capture | Composition possédée par le renderer |
| --- | --- | --- |
| AMF | surfaces D3D11/mémoire, capacités OpenCL, rotation, tone mapping, pistes texte/graphiques | transferts D3D11/OpenCL, copie en mémoire, overlay et format alpha |
| VideoToolbox | surface utilisable selon FFmpeg, géométrie, désentrelacement, tone mapping natif ou Metal, pistes | upload conditionnel, `scale_vt`, tone mapping, overlays et téléchargement |
| RKMPP | surfaces, support AFBC de l'encodeur, limites de ratio RGA, géométrie, tone mapping, pistes | AFBC, scaling en deux passes, format intermédiaire NV15, transferts DRM/OpenCL, upscale des sous-titres par RGA |

Chaque backend possède des variantes de plan immuables logiciel et matériel. Le parcours
logiciel/copy-back réutilise `SoftwarePipelineRenderer`. La capture résout les capacités,
les paramètres de géométrie et les chemins ; le renderer ne consulte aucun job, service,
configuration, périphérique ou API de plateforme. Les conditions de version FFmpeg portent
sur les capacités de surface, et ne créent pas de coexistence entre anciennes API clients.

Les six anciennes entrées publiques sont supprimées : `GetAmdVidFilterChain`,
`GetAmdDx11VidFiltersPrefered`, `GetAppleVidFilterChain`, `GetAppleVidFiltersPreferred`,
`GetRkmppVidFilterChain` et `GetRkmppVidFiltersPrefered`. Les points de routage privés
capturent un plan puis invoquent leur renderer ; aucun forwarder ou flag de coexistence.

La référence statique, enregistrée sur #421 (`19079c53da`) avant toute extraction, contient
281 graphes explicites (80 AMF, 85 VideoToolbox, 116 RKMPP), et 116 réponses complètes de la
route de production RKMPP/Linux. Elle couvre les sorties matérielles/logiciel/MJPEG, SDR/HDR,
SRT/ASS/PGS, rotation, désentrelacement/FPS, alpha, les grandes réductions d'image et les
surfaces AFBC. Les tests de capture vérifient l'indépendance aux mutations du job, des options
et des capacités ; les garde-fous de dépendances et d'immuabilité couvrent les sept espaces.
Les tests ne régénèrent jamais le fichier de référence.

AMF et VideoToolbox sont caractérisés avec des entrées explicites depuis leurs méthodes
d'origine sur Linux. Leur démarrage natif Windows/macOS et l'exécution sur matériel AMD,
Apple ou Rockchip restent à valider. Les graphes HDR/Dolby Vision/3D ne constituent pas une
acceptation matérielle. Les tests FFmpeg/session valident séparément les parcours logiciels.

La sélection des encodeurs/décodeurs et des devices, les paramètres qualité/débit, les helpers
partagés de géométrie et de formatage, le placement FPS, le mapping, l'assemblage final et le
lancement de FFmpeg restent aux étages existants. Le diagnostic `TranscodePlan` reste
un diagnostic ; le plan d'exécution Sessions conservé reste autoritaire. L'étape 5 de #129
reste ouverte pour ces responsabilités et le découpage des services de bibliothèque.

## Préréglages et contrôle du débit vidéo — consolidation, 2026-12-17

Pour HLS et la lecture progressive, `EncodingHelper.CaptureVideoQuality` rassemble les
décisions qui dépendent du flux, du pilote, du noyau et de la version de FFmpeg. Le plan
immuable `VideoQualityPlan` contient notamment le profil validé, le niveau plafonné, la
cadence et le plan de débit `VideoRateControlPlan`. La configuration fournit toujours
un préréglage, ce qui a permis de supprimer la valeur de secours des contrôleurs.

`VideoQualityRenderer` produit les options dans l’ordre attendu par les commandes
existantes. Les options Intel précèdent le préréglage et le débit, délégués à
`VideoRateControlRenderer`. Suivent la cadence, le profil, le niveau et les paramètres
propres à l’encodeur. Les deux moteurs de rendu fonctionnent sans accès aux services.
Les niveaux non finis sont ignorés et la conversion HEVC QSV utilise un point décimal
quelle que soit la langue du serveur.

Les tests couvrent les arguments logiciels et matériels, les bornes du CRF, les débits
absents, la saturation des tampons QSV et les restrictions de profil et de niveau.
Les tests de lecture progressive et de transcodage vérifient séparément les parcours
sur serveur. Le démarrage sur matériel reste à valider. La sélection des périphériques
et des codecs et l’assemblage final restent à traiter dans l’étape 5 de #129.

## Sélection du décodeur matériel — consolidation, 2026-12-17

`HardwareInputPlanner.SelectDecoder` rassemble les capacités du système et de FFmpeg
pour le périphérique configuré. `HardwareDecoderSelector` valide les formats acceptés par
chaque famille et construit un `HardwareDecoderPlan`. Ce plan distingue le décodeur
d’entrée de l’encodeur de sortie. Par exemple, QSV peut utiliser VAAPI sous Linux ou
D3D11VA sous Windows pour le décodage natif.

Les filtres et le tone mapping utilisent directement le champ `Backend`. Seul
`HardwareDecoderRenderer` traduit le plan en options d’entrée FFmpeg. La commande
d’entrée réutilise la même décision pour `-noautoscale`. Le plan par défaut laisse
FFmpeg choisir le décodeur sans forcer une accélération.

- Les alias AVC et H.265 suivent les règles H.264 et HEVC, y compris les extensions
  de plage HEVC. Les formats de pixels 10 et 12 bits conservent leur profondeur quand
  les métadonnées du conteneur sont incohérentes.
- Un décodeur nommé QSV ou CUVID exige une accélération disponible et un format
  autorisé. Il ne peut plus réactiver une profondeur désactivée.
- RKMPP conserve les limites de redimensionnement 16× et 8× pour AFBC, avec exclusion
  d’AV1 pour AFBC. VideoToolbox conserve ses restrictions Apple Silicon et macOS.

Les tests du sélecteur simulent les capacités et vérifient les arguments par plateforme.
Les références de filtres restent inchangées. Le scénario de repli VAAPI simule
une panne de FFmpeg. Ces vérifications laissent la validation physique des GPU ouverte.

## Encodeurs et initialisation des périphériques — consolidation, 2026-12-17

`VideoEncoderSelection` représente l’encodeur retenu et le périphérique qu’il utilise.
La sélection vérifie les capacités de FFmpeg, le type de source et les autorisations du
serveur et de la tâche. Pour MJPEG sur VAAPI, seule l’extraction d’images sur Intel iHD
fournit une qualité explicite. Le transcodage MJPEG reste donc logiciel sur VAAPI.

`HardwareInputPlanner.Plan` choisit l’encodeur, le décodeur et le périphérique pour
une invocation de FFmpeg. `EncodingHelper.BuildInput` retourne les arguments d’entrée
et ce `VideoInputPlan`. La commande HLS, la lecture progressive et l’extraction d’images
réutilisent le décodeur retenu pour les filtres. Les réglages de qualité QSV utilisent
également ce choix pour le contournement i915. L’extraction peut conserver le décodage matériel
quand elle désactive l’encodage matériel. Si les deux sont logiciels, aucune initialisation
de périphérique ni variable de pilote n’est ajoutée.

`HardwareDevicePlan` contient les choix propres à chaque plateforme. Le rendu commence
par les périphériques parents, puis les périphériques dérivés, le choix du périphérique
des filtres et les options du décodeur. Les variables i965 et AMD restent limitées au
processus enfant. Les essais de démarrage utilisent le même rendu pour initialiser
les périphériques. Ils gardent une source synthétique et leurs propres filtres de transfert.
L’essai AMF initialise désormais le périphérique D3D11 du fournisseur AMD.

Sous Linux, la sonde et la lecture choisissent le nœud de rendu QSV dans le même ordre.
Si `QsvDevice` est vide, elles consultent `VaapiDevice`. Un chemin QSV explicite absent
ne déclenche pas ce repli. La sonde exige un fichier existant. En lecture, sans nœud
utilisable, FFmpeg peut chercher le périphérique Intel par identifiant fournisseur ou
pilote du noyau selon sa version.

L’assemblage final des commandes et l’exécution restent distincts de cette extraction.
Les tests de rendu ne remplacent pas la validation des pilotes sur les machines cibles.

## Entrées FFmpeg et analyse des flux — consolidation, 2026-12-17

`FfmpegInputBuilder` assemble les entrées dans l’ordre attendu par `StreamMapping`.
La source principale précède les sous-titres externes puis l’audio externe. Le constructeur
calcule une seule position de reprise et la répète avant chaque entrée. Pour un remux HLS,
il ajoute une demi-seconde pour viser la bonne image clé, puis limite la position pour
laisser cinq secondes de contenu si la durée est connue.

`GetFFmpegProbeOptions` applique les mêmes valeurs à FFmpeg et à ffprobe. La durée
d’analyse de la source, convertie en microsecondes sur 64 bits, prime sur la configuration
du serveur. Une entrée TV fournie par le serveur utilise `pipe:0` sans options HTTP ou RTSP.
L’extraction d’images conserve ses propres options de lecture et de positionnement.

## Filtres vidéo communs — consolidation, 2026-12-17

`EncodingHelper` choisit la surface de désentrelacement et vérifie les capacités du pilote.
Les composants de `MediaEncoding/Filters` utilisent ensuite uniquement les valeurs capturées.

- `VideoGeometry` calcule les dimensions paires, les contraintes de rapport de taille et
  les dimensions des sous-titres. Si une dimension manque et que la requête ne la fournit
  pas, le filtre peut encore convertir le format sans imposer de taille.
- `VideoToneMapping` rend les paramètres HDR selon le filtre et les modes disponibles dans
  FFmpeg. `VideoProcAmp` applique les mêmes bornes de luminosité et de contraste à QSV et VA-API.
- `VideoDeinterlacing` autorise le doublement de cadence sur demande jusqu’à 30 images
  par seconde. QSV conserve son mode fixe.
- `VideoFilterGraph` relie les chaînes immuables des sept moteurs. Il place la conversion
  de cadence après le désentrelacement quand celui-ci est actif. Les sous-titres graphiques
  utilisent la piste sélectionnée, les superpositions de texte génèrent leur source alpha.

## Capacités matérielles et sélection HDR — consolidation, 2026-12-17

Au démarrage, `HardwareSelectionPlanner` choisit un périphérique après un essai d’encodage.
Pour chaque lecture, `VideoPipelineCapabilities` consulte les résultats de détection exposés
par `IMediaEncoder`. La plateforme, l’architecture et la version du système sont explicites
pour permettre de tester les règles Linux, Windows et macOS sur une même machine.

Le choix du décodeur, la possibilité de conserver les images en mémoire vidéo et la
disponibilité des filtres sont trois décisions distinctes. Si un filtre requis manque,
certains décodeurs peuvent encore renvoyer les images en mémoire centrale. VideoToolbox
possède en plus un seuil de version FFmpeg pour les surfaces matérielles.

`VideoSignal` regroupe la plage dynamique, son type et la profondeur détectée. Le format
des pixels prime sur la profondeur annoncée par le conteneur. `ToneMappingSupport` indique
les conversions possibles pour le décodeur déjà retenu. Par exemple, un flux Dolby Vision
sans couche de base HDR10 exige que le décodeur expose les métadonnées RPU. Pour RKMPP,
ce chemin requiert HEVC et FFmpeg 7.1.1 ou ultérieur.

Les tests de `VideoPipelineCapabilitiesTests` simulent les capacités. Les essais sur GPU
physique restent nécessaires pour valider chaque combinaison de pilote et de matériel.

Les sections suivantes conservent le diagnostic et le séquencement historiques ; leurs noms
`MediaBrowser.*` et numéros de ligne ne décrivent pas l'arbre après cette extraction.

## État actuel confirmé (fichiers clés)

| Classe | Fichier | Lignes | Rôle actuel |
|---|---|---|---|
| `EncodingHelper` | `MediaBrowser.Controller/MediaEncoding/EncodingHelper.cs` | 7987 | tout: décodeur, encodeur, device args, filtres, HLS, tone mapping |
| `EncodingJobInfo` | `MediaBrowser.Controller/MediaEncoding/EncodingJobInfo.cs` | 735 | base mutable partagée API/encoding (commentaire L21: "common base class... for now") |
| `StreamState` | `MediaBrowser.Controller/Streaming/StreamState.cs` | 183 | hérite EncodingJobInfo, ajoute HTTP + live source + `Dispose()` synchrone (L171-176, commentaire "REVIEW" L170) |
| `TranscodingJob` | `MediaBrowser.Controller/MediaEncoding/TranscodingJob.cs` | 288 | 1 `Process` unique par job |
| `TranscodeManager` | `MediaBrowser.MediaEncoding/Transcoding/TranscodeManager.cs` | 757 | `StartFfMpeg()` L371-540: construit `Process` brut direct (L417-435), attend fichier de sortie en polling (L510-513) |
| `JobLogger` | `MediaBrowser.Controller/MediaEncoding/JobLogger.cs` | 164 | `ParseLogLine()` L62-161: split `stderr` sur espaces, cherche `fps=`/`time=`/`size=`/`bitrate=` |
| `EncoderValidator` | `MediaBrowser.MediaEncoding/Encoder/EncoderValidator.cs` | 699 | `GetProcessOutput()` L636-665: ne lit qu'UN flux (stdout OU stderr) selon param `readStdErr` — l'autre non consommé |
| `MediaEncoder` | `MediaBrowser.MediaEncoding/Encoder/MediaEncoder.cs` | 1404 | singleton, listes globales encodeurs/décodeurs/hwaccels |

**Mutation env globale confirmée** — `EncodingHelper.cs`:
- L1053-1054: `Environment.SetEnvironmentVariable("LIBVA_DRIVER_NAME", "i965")` + `..._JELLYFIN`
- L1072: `Environment.SetEnvironmentVariable("AMD_DEBUG", "noefc")`

Ces deux lignes mutent le process serveur entier, pas seulement le futur process FFmpeg. Confirme le point 7 du diagnostic original.

**Device args backends** déjà séparés par méthode (bonne nouvelle, base réutilisable) :
- `GetRkmppDeviceArgs()` L825, `GetVideoToolboxDeviceArgs()` L833, `GetVaapiDeviceArgs()` L910, `GetQsvDeviceArgs()` L947, `GetHwaccelType()` L6587.

---

## Ordre de PR (identique à la proposition initiale, confirmé faisable)

### PR 1 — Tests de caractérisation
Aucun fichier à toucher. Construire matrice de commandes attendues (software/VAAPI/QSV/NVENC/AMF/VideoToolbox/RKMPP × HDR/SDR × sous-titres × H264/HEVC/AV1 × progressive/HLS/live) en snapshot-testant `EncodingHelper.GetVideoEncoder()` (L480) et consorts tels quels. Zéro risque, sert de filet pour tout le reste.

### PR 2 — `FfmpegCommand` + `IFfmpegProcessRunner`
Nouveaux types dans `MediaBrowser.Controller/MediaEncoding/`:
```csharp
public sealed record FfmpegCommand(string Executable, ImmutableArray<string> Arguments, ImmutableDictionary<string, string> Environment, string? WorkingDirectory);
```
Point d'injection unique: `TranscodeManager.StartFfMpeg()` L417-435 construit aujourd'hui `Process`/`ProcessStartInfo` en dur. Remplacer par `IFfmpegProcessRunner.StartTranscodeAsync(command, ct)`.
`EncoderValidator.GetProcessOutput()` L636-665 et `GetProcessExitCode()` L668-691 basculent sur `RunProbeAsync()` — corrige au passage le bug de flux non consommé (L663: un seul de `StandardError`/`StandardOutput` est lu, l'autre peut saturer son buffer et bloquer le process).
Les deux `Environment.SetEnvironmentVariable` globaux (L1053-1072) deviennent des entrées dans `FfmpegCommand.Environment`, plus jamais posés sur le process serveur.

### PR 3 — Progression structurée + classification erreurs
Remplacer `JobLogger.ParseLogLine()` (L62-161, parsing `stderr` humain fragile) par lancement avec `-progress pipe:1 -nostats`, parsing clé=valeur strict (`out_time_us`, `total_size`, `progress=continue/end`). `stderr` reste réservé diagnostics → alimente un nouveau `FfmpegErrorClassifier` (catégories: DeviceUnavailable, PermissionDenied, UnsupportedCodec, EncoderSessionLimit, DeviceInitializationFailed, FilterInitializationFailed, InvalidInput, ResourceExhausted, Unknown).
Touche `TranscodeManager.StartFfMpeg()` L505 (`new JobLogger(...).StartStreamingLog(...)`) et l'appel `state.ReportTranscodingProgress()` L159 de `JobLogger`.

### PR 4 — `TranscodeSession` / `TranscodeAttempt`
`TranscodingJob` (288 lignes, un seul `Process`) devient conteneur de session ; nouvelle classe `TranscodeAttempt` porte `Process` + `FfmpegCommand` + log + résultat. `TranscodeManager.OnFfMpegProcessExited()` L640 et `OnTranscodeBeginning()` L576-609 adaptés pour créer une tentative au lieu de fermer directement la session. Toujours 1 seule tentative activée dans cette PR — le fallback multi-tentatives vient en PR 9.

### PR 5 — Extraction renderers par backend
`EncodingHelper.cs` (7987 lignes) éclaté. Les méthodes device-args (L825-953) et `GetHwaccelType()` (L6587) sont déjà isolées — bon point de départ pour extraire `VaapiPipelineRenderer`, `QsvPipelineRenderer`, etc. Chaque renderer reçoit un `TranscodePlan` déjà décidé, ne relit pas la config globale. Un backend à la fois, avec les tests PR 1 comme garde-fou de non-régression.

### PR 6 — Capacités par périphérique
`MediaEncoder` (1404 lignes, singleton, listes globales `SupportsEncoder`/`SupportsDecoder`/`SupportsHwaccel`) devient producteur de `HardwareCapabilitySnapshot` par device. Point de départ concret de l'autodétection.

### PR 7-9 — Planner diagnostic → sélection auto → fallback
Dans cet ordre, chacun activable/désactivable indépendamment.

---

## Refactor transverse à faire en parallèle (pas bloquant, mais à ne pas oublier)

- **`EncodingJobInfo`/`StreamState`** (PR indépendante, peut suivre PR 4) : séparer en `StreamingRequest` (immuable) / `TranscodeRequirements` / `TranscodePlan` / `TranscodeRuntimeState` mutable. `StreamState.Dispose()` L161-182 ferme une source live de façon synchrone dans un `Dispose()` — à corriger en même temps (le commentaire `// REVIEW` L170 le signale déjà comme suspect dans le code même).
- **Nullable reference types** : `EncodingHelper`, `EncodingJobInfo`, `IMediaEncoder`, `MediaEncoder`, `JobLogger` ont `#nullable disable` en tête de fichier (confirmé L1 de `JobLogger.cs` et `EncodingJobInfo.cs`). Ne pas convertir tout le fichier existant — mais chaque nouvelle classe extraite (renderers, `FfmpegCommand`, `TranscodeSession`) naît nullable-enabled dès le départ.

## Ce qui NE doit PAS être fait avant l'autodétection
- Déplacer bêtement les branches VAAPI/QSV/NVENC/AMF/VideoToolbox/RKMPP dans 6 fichiers sans changer le couplage (réduit taille fichier, pas dette).
- "Grand nettoyage" du service locator / statics (`BaseItem`, `Episode`) — trop transversal, à faire domaine par domaine plus tard, pas un préalable HWA.
- Réécriture Rust — écarté: coût GPU/codec est dans FFmpeg pas dans l'orchestrateur C#, casserait le système de plugins .NET existant, ne résout aucune des règles fonctionnelles (Dolby Vision, profils client, HLS timestamps).
