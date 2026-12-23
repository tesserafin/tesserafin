# Ambition produit du serveur

Vision posée le 18 juillet 2026. Elle dit pour quel produit le serveur est construit. L'état et
l'ordre des travaux sont dans [la feuille de route](https://github.com/tesserafin/tesserafin/issues/129).

## Principe directeur

Le serveur doit avoir **au moins le même niveau d'ambition que les clients**, mais pas sous la forme d'une multiplication visible de fonctionnalités. Son ambition doit être celle d'une **plateforme média moderne, automatisée, stable et extensible**, sur laquelle `tesserafin-web`, Android, iOS et les futurs clients TV deviennent simplement différentes expressions du même produit.

> **Tesserafin Server ne devrait pas être « Jellyfin avec un backend mieux rangé ». Il devrait devenir le système d'exploitation personnel de la médiathèque.**

## Le rôle du serveur dans Tesserafin — quatre couches

1. **Tesserafin Server** : vérité métier, médiathèque, utilisateurs, lecture, automatisation et orchestration.
2. **Tesserafin SDK** : contrat officiel, généré et versionné entre serveur et clients.
3. **Clients officiels** : web, Android, iOS, TV.
4. **Écosystème ouvert** : plugins, intégrations et clients tiers.

Le serveur ne doit donc pas contenir de comportement spécifique à `tesserafin-web`. Il doit exposer des capacités assez propres pour que chaque client propose une expérience native sans réimplémenter la logique métier.

C'est le rôle des Sessions de lecture, des capacités déclarées par le client, du contrat OpenAPI et du SDK généré : ce n'est pas seulement un travail technique, c'est la fondation du produit Tesserafin.

## 1. Une expérience presque sans configuration

Premier grand différenciateur :

> **Installer Tesserafin, indiquer ses bibliothèques, puis obtenir automatiquement une configuration correcte.**

Côté serveur cela implique :

- détection automatique du matériel ;
- choix automatique de l'accélération matérielle ;
- détection des codecs, profils HDR, tone mapping et capacités d'encodage ;
- analyse des capacités du stockage et du réseau ;
- réglages de transcodage raisonnables par défaut ;
- contrôle automatique de la santé de l'installation ;
- diagnostics compréhensibles plutôt que des logs cryptiques.

L'utilisateur avancé doit toujours pouvoir reprendre le contrôle, mais comprendre VA-API, NVENC, QSV, les devices Docker ou les formats HDR ne doit pas être un prérequis au démarrage.

C'est probablement **le chantier produit serveur le plus distinctif** face à Jellyfin.

## 2. Une architecture de lecture véritablement unifiée

La lecture ne doit plus être un empilement de décisions dispersées entre serveur, web et clients natifs. Le serveur doit disposer d'un moteur de planification explicite :

```text
Media source
    ↓
Client capabilities
    ↓
User and server policies
    ↓
Playback planner
    ↓
Direct play / remux / transcode
    ↓
Observable playback session
```

Le résultat d'une décision de lecture doit pouvoir expliquer :

- pourquoi le direct play a été refusé ;
- pourquoi un remux a été choisi ;
- pourquoi le transcodage est nécessaire ;
- quelle piste audio ou sous-titre pose problème ;
- quelle limitation vient du client ;
- quelle limitation vient du serveur ;
- quelle alternative serait possible.

Cible finale, côté interface :

> « Transcodage vidéo parce que ce téléviseur ne prend pas en charge l'AV1 Main 10. L'audio est copié sans modification. »

Les Sessions de lecture doivent être le noyau de cette architecture, pas simplement une route HTTP de plus : un cycle de vie complet, et non un appel unique de négociation.

```text
POST Playback/Sessions              → création de la session et décision de lecture
GET  Playback/Sessions/{id}/Stream  → livraison de l'URL de lecture
PUT / GET sur la session            → changement de piste (audio, sous-titre, qualité)
DELETE                              → fin de session et libération des ressources
```

## 3. Un serveur orienté capacités, pas clients nommés

Le serveur ne doit pas contenir de branches du type :

```text
if client == webOS
if client == Android
if client == Safari
```

Il doit raisonner en capacités déclarées : codecs ; conteneurs ; profils ; HDR ; Dolby Vision ; formats audio ; sous-titres ; contraintes réseau ; mode d'affichage ; possibilités de décodage sécurisé ou matériel.

Cela unifie web, smartphone et TV **sans les forcer à partager la même interface** : les clients restent natifs et différents, mais parlent tous le même langage de capacités. C'est aussi ce qui rend crédible la suppression progressive des détections matérielles et TV historiques de `tesserafin-web`.

## 4. Une véritable couche métier indépendante des interfaces

Le serveur doit porter les concepts riches que les clients ne devraient pas avoir à reconstruire :

- page d'accueil personnalisée ;
- reprise de lecture ;
- recommandations ;
- collections intelligentes ;
- relations entre œuvres ;
- éditions multiples d'un film ;
- versions cinéma, director's cut, 4K, remaster, etc. ;
- préférences linguistiques ;
- politiques de sélection audio et sous-titres ;
- profils enfants et restrictions ;
- synchronisation de l'état entre appareils ;
- téléchargements hors ligne ;
- historique et progression cohérents.

Aujourd'hui, beaucoup d'expériences média sont construites dans le client à partir de primitives faibles. Tesserafin doit inverser cette logique : **le serveur expose une expérience structurée**, les clients décident comment la présenter.

## 5. Une médiathèque beaucoup plus fiable

La médiathèque est le cœur du serveur ; elle mérite davantage qu'un scanner de fichiers amélioré.

**Identité stable des médias.** Un élément ne doit pas perdre son identité parce qu'il est renommé, déplacé, remplacé par une meilleure version ou réorganisé dans un autre dossier. Cela demande une stratégie mêlant chemins, identifiants externes, empreintes et métadonnées persistantes.

**Modèle propre des versions et éditions.** Une œuvre doit être distincte de ses fichiers physiques :

```text
Œuvre
 ├── Édition cinéma
 │    ├── Version 1080p
 │    └── Version 4K HDR
 └── Director's Cut
      └── Version 4K Dolby Vision
```

Cette distinction simplifierait énormément les interfaces et la sélection automatique de la meilleure version.

**Scanner observable et récupérable.** Le serveur doit montrer ce qu'il analyse, les erreurs rencontrées, les fichiers ignorés, les associations incertaines, l'origine des métadonnées et les conflits détectés. Un scan interrompu ou un fournisseur indisponible ne doit pas laisser la base dans un état ambigu.

## 6. Une personnalisation serveur structurée

Plusieurs thèmes de base sont prévus pour `tesserafin-web`, avec réduction du boilerplate des thèmes tiers. Le serveur peut soutenir cela sans devenir responsable du CSS. Il peut exposer :

- identité visuelle de l'instance ;
- logo, couleurs et arrière-plans ;
- sections d'accueil configurables ;
- navigation activée ;
- fonctionnalités disponibles ;
- politiques éditoriales ;
- collections mises en avant ;
- configuration par utilisateur ou groupe.

Les thèmes consommeraient ensuite des composants Tesserafin standards et des **design tokens** communs. Une même identité d'instance pourrait alors être interprétée par `tesserafin-web`, Android, iOS et TV, sans exiger que toutes les interfaces soient visuellement identiques.

## 7. Une extensibilité plus sûre que les plugins Jellyfin actuels

Les plugins doivent rester possibles — Tesserafin Server et son API restent ouverts — mais ils ne doivent pas pouvoir modifier arbitrairement l'ensemble du processus serveur. Il faut tendre vers plusieurs niveaux d'extension : fournisseurs de métadonnées ; authentification ; notifications ; automatisations ; stockage ; hooks de médiathèque ; intégrations domotiques ; traitements média ; extensions d'interface déclaratives ; services externes via webhooks ou API.

Chaque extension déclare ses capacités et ses permissions. Le serveur conserve l'autorité sur les données métier, la validation des résultats et les écritures. Le contrat proposé est la [RFC-0011](https://github.com/tesserafin/tesserafin-web/blob/main/docs/tesserafin/RFC-0011-extension-platform-v2.md).

## 8. Une exploitation de niveau professionnel, même à domicile

Tesserafin restera principalement auto-hébergé, mais l'auto-hébergement ne doit pas transformer l'utilisateur en administrateur système à temps partiel. Le serveur doit proposer :

- page de santé complète ;
- sauvegarde et restauration guidées ;
- migrations de base fiables ;
- métriques et traces structurées ;
- journal d'audit ;
- diagnostic exportable avec données sensibles supprimées ;
- mises à jour contrôlées ;
- vérification de compatibilité avant migration ;
- possibilité de revenir en arrière lorsque c'est réaliste ;
- notifications en cas de disque plein, scan bloqué ou transcodage défaillant.

À terme, PostgreSQL peut avoir du sens pour les grosses installations, mais **PostgreSQL ne doit pas devenir un prérequis** : SQLite doit rester une excellente solution par défaut pour un serveur domestique.

## 9. Une architecture réseau et multi-instance moderne

À moyen terme, le serveur doit prendre en charge proprement : accès distant sécurisé ; découverte locale ; liens d'invitation temporaires ; authentification moderne ; passkeys ; gestion des appareils ; révocation de sessions ; proxy inverse correctement détecté ; plusieurs serveurs dans un même client ; éventuellement fédération ou recherche entre plusieurs instances.

Il faut éviter de construire un compte Tesserafin central obligatoire : cela recréerait exactement la dépendance de plateforme façon Plex que ce projet veut éviter. Un éventuel service en ligne doit rester **facultatif** — documentation, découverte de plugins, compte développeur, relais optionnel ou simplification de connexion — jamais un péage imposé entre l'utilisateur et son propre serveur.

## Ce que Tesserafin Server ne doit pas devenir

**Pas une plateforme SaaS déguisée.** Le serveur doit rester intégralement utilisable sans compte cloud Tesserafin.

**Pas un backend réservé aux apps officielles.** L'API et le SDK restent documentés et accessibles. La différenciation commerciale vient de la qualité des apps officielles, de la marque, du support et de l'intégration, pas d'un verrou artificiel.

**Pas une réécriture totale permanente.** La refonte DI et les frontières métier étaient nécessaires, mais le serveur ne doit pas rester indéfiniment en phase de « préparation à la préparation ». Règle d'engagement : **chaque nouveau chantier structurel doit être justifié par une capacité produit concrète.**

**Pas une réécriture en Rust du serveur entier.** Des composants média, outils d'analyse ou services ciblés pourraient éventuellement être écrits en Rust. Réécrire tout le serveur ferait perdre plusieurs années sans résoudre automatiquement les problèmes de modèle métier, d'UX ou de compatibilité.

## Vision produit — les trois familles

**Tesserafin Server** — organise, comprend, sécurise et diffuse la médiathèque.

**Tesserafin Web** — interface de référence pour la découverte, la lecture, l'administration et la personnalisation.

**Tesserafin Android, iOS et TV** — expériences natives optimisées pour leur appareil, alimentées par le même modèle produit.

Le serveur porte les fonctionnalités partagées ; les clients portent l'interaction propre à chaque écran.

## Les grands chantiers

L'ordre importe : ne pas lancer dix grands chantiers en parallèle.

**Le serveur qui choisit correctement** : moteur de capacités ; explication des décisions ; autodétection matérielle ; sélection automatique du transcodage ; politique HDR et Dolby Vision ; diagnostics de lecture ; tests de compatibilité entre serveur et clients.

**Un modèle de médiathèque moderne** : œuvre distincte des fichiers ; éditions et versions ; identité stable ; rescans incrémentaux fiables ; provenance des métadonnées ; résolution des conflits ; meilleures collections et relations. Probablement le plus gros chantier métier après la lecture.

**Une plateforme pour plusieurs clients** : accueil produit par des primitives serveur ; synchronisation des préférences ; téléchargements hors ligne ; gestion des appareils ; politiques audio et sous-titres ; profils et permissions modernisés ; personnalisation d'instance consommable par tous les clients.

**Un écosystème** : SDK plugin stabilisé ; permissions d'extensions ; registre officiel facultatif ; documentation développeur ; exemples minimaux ; compatibilité contrôlée ; éventuel portail en ligne.

## Verdict d'ambition

L'ambition serveur doit être **plus profonde que spectaculaire**. Les apps peuvent impressionner immédiatement par leur finition ; `tesserafin-web` peut impressionner par son interface, ses thèmes et sa fluidité. Le serveur, lui, doit impressionner parce que :

- tout fonctionne avec moins de réglages ;
- les décisions de lecture sont correctes et explicables ;
- les clients restent parfaitement synchronisés ;
- la médiathèque ne se désorganise pas ;
- les mises à jour sont sûres ;
- les extensions ne fragilisent pas l'ensemble ;
- l'utilisateur garde la pleine maîtrise de son serveur.

La cible n'est donc pas « un meilleur serveur Jellyfin ». C'est :

> **un serveur média local-first qui possède la simplicité d'un produit grand public, la transparence de l'open source et la solidité architecturale d'une plateforme conçue pour plusieurs clients officiels.**

## Cible NAS — distribution et installation

Le NAS est probablement l'un des environnements naturels de Tesserafin. Jellyfin y est déjà très souvent installé, et Tesserafin peut faire mieux en traitant le NAS comme une **cible de premier rang**, pas comme un serveur Linux quelconque. Point important : **le NAS héberge surtout le serveur Tesserafin** ; les interfaces restent accessibles via navigateur, TV, mobile ou applications natives.

### Expérience d'installation idéale

1. ouvrir le catalogue d'applications du NAS ;
2. cliquer sur **Installer Tesserafin** ;
3. sélectionner les dossiers Films, Séries et Musique ;
4. laisser Tesserafin détecter automatiquement le matériel ;
5. créer le compte administrateur ;
6. commencer à regarder.

L'utilisateur ne devrait normalement pas avoir à manipuler Docker, des ports, des UID/GID, FFmpeg ou des variables d'environnement.

### Trois niveaux de distribution

**1. Applications NAS officielles** — meilleure expérience utilisateur : Synology Package Center ; QNAP App Center ; TrueNAS Apps ; Unraid Community Applications ; éventuellement Asustor et TerraMaster. Chaque package installe en interne le même serveur Tesserafin mais adapte automatiquement les permissions, les volumes, les ports, le démarrage automatique, les mises à jour, l'accès au GPU et les sauvegardes. Difficulté : chaque constructeur a son propre système de packaging — il faut maintenir plusieurs petits wrappers autour d'un cœur commun.

**2. Image Docker officielle** — socle universel, et probablement la première version à produire : image `ghcr.io/tesserafin/server` multiarchitecture ; support `amd64` et `arm64` ; configuration persistante ; migrations automatiques ; health check ; tags `stable`, `beta` et versionnés ; Docker Compose très simple ; détection et exposition guidée des GPU Intel, AMD et Nvidia. Un utilisateur avancé installe avec un Compose minimal ; les packages NAS utilisent la même image en arrière-plan.

**3. Installateur Tesserafin assisté** — page ou petit assistant demandant le modèle du NAS, les dossiers multimédias, la présence éventuelle d'un GPU, le port et le nom du serveur, puis générant la configuration correcte ou guidant directement l'installation.

### Le vrai défi : l'accélération matérielle

L'installation du conteneur est relativement simple. Ce qui rend aujourd'hui les serveurs multimédias pénibles sur NAS, c'est le transcodage matériel : `/dev/dri` pour Intel ou AMD ; pilotes Nvidia ; VideoToolbox sur macOS (hors NAS classique) ; droits d'accès aux périphériques ; codecs réellement supportés par le processeur ; différences entre modèles d'une même marque.

Le travail prévu sur la **détection automatique de l'accélération matérielle** (§1 ci-dessus) est donc particulièrement précieux sur NAS. Tesserafin devrait pouvoir afficher :

> Intel Quick Sync détecté — AV1 decode, HEVC 10-bit decode et H.264 encode activés.

Et en cas d'échec :

> L'accélération matérielle est disponible, mais Tesserafin n'a pas accès au périphérique vidéo. Cliquez ici pour corriger la configuration.

L'idéal serait que les packages officiels configurent cela automatiquement.

### Architecture de distribution recommandée

```text
Tesserafin Server
    ↓
Image OCI/Docker officielle multiarchitecture
    ↓
Adaptateurs de plateformes
    ├── Docker Compose
    ├── Unraid template
    ├── TrueNAS app
    ├── Synology package
    ├── QNAP package
    └── Kubernetes/Helm plus tard
```

Le serveur et sa logique d'installation restent communs ; les intégrations NAS ne contiennent presque aucune logique métier.

### Ce que Tesserafin doit ajouter spécifiquement pour les NAS

- détection automatique des dossiers partagés ;
- avertissement lorsqu'un dossier n'est pas accessible en écriture ;
- mode de fonctionnement adapté aux disques en veille ;
- limitation des analyses lourdes aux horaires choisis ;
- sauvegarde/export de la configuration en un clic ;
- restauration après migration vers un autre NAS ;
- surveillance de l'espace disponible ;
- prise en charge des chemins réseau SMB/NFS ;
- installation optionnelle de Tesserafin Web dans le serveur ;
- bouton de mise à jour avec retour arrière automatique ;
- diagnostic téléchargeable sans données personnelles.

### Ordre de réalisation conseillé

Ne pas commencer par six packages natifs.

**Phase 1 — fondation** : image Docker/OCI officielle ; `docker-compose.yml` de référence ; amd64 + arm64 ; assistant de premier démarrage ; détection matérielle ; migrations et sauvegardes fiables.

**Phase 2 — plateformes ouvertes** : template Unraid ; application TrueNAS ; documentation Portainer ; éventuellement Helm. Ces plateformes se prêtent bien aux conteneurs et permettent de valider l'expérience sans construire un package propriétaire complet.

**Phase 3 — NAS grand public** : package Synology ; package QNAP ; Asustor/TerraMaster selon la demande.

### Positionnement produit

> **Tesserafin transforme votre NAS en plateforme multimédia personnelle, sans configuration complexe.**

Éviter une séparation artificielle du type « Tesserafin NAS Edition » : le serveur reste le même partout. En revanche, le site peut proposer un parcours **Installer sur mon NAS** très visible.

Conclusion : non seulement Tesserafin peut fonctionner sur NAS, mais il doit être conçu **dès maintenant** en considérant le NAS comme une cible principale. La combinaison image officielle, accélération matérielle automatique, packages natifs et assistant de migration constituerait un avantage concret face à Jellyfin.
