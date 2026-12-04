# On-Behalf-Of avec Microsoft Entra ID : ce qui a changé

Ce document résume les changements du 4 décembre 2026 pour que la gateway du store appelle un serveur MCP protégé par
Entra ID **au nom de l'utilisateur** (On-Behalf-Of, OBO) : comment le backend obtient le jeton de l'utilisateur, quelles
applications Azure sont nécessaires et ce qu'il faut ajouter dans `appsettings`.

| Commit | Changement |
|---|---|
| `854c05b` | Exemple [samples/EntraMcpServer](../samples/EntraMcpServer/README.md) : serveur MCP protégé par Entra ID (`whoami`, `greet`). |
| `82b135d` | Le formulaire de publication accepte `http://` sur `127.0.0.1` / `localhost` (serveurs locaux). |
| `12c49e5` | La permission OBO se met sur l'app **backend** du store, pas sur l'app navigateur. |
| `84eb13a` | OBO fonctionne depuis la **connexion au site** (bouton *Test connection*), sans client MCP. |
| `875b1a7` | OBO à partir du **jeton de l'appelant** : une app cliente avec sa propre inscription Entra appelle la gateway directement. |
| `236e9b7` | Exemple [samples/GatewayClient](../samples/GatewayClient/README.md) : cette app cliente. |
| `4f8ffab` | Les utilisateurs Entra sont identifiés par `oid` (et plus par `sub`, qui change d'une app à l'autre). |

## 1. Le principe

On-Behalf-Of est un échange de jeton chez Entra ID (`grant_type=urn:ietf:params:oauth:grant-type:jwt-bearer`,
`requested_token_use=on_behalf_of`) : l'app **backend** du store présente un jeton de l'utilisateur émis **pour elle**
(l'*assertion*, `aud` = l'app backend) avec son secret, et reçoit un jeton du même utilisateur pour l'API du serveur MCP
(par ex. `api://<app-du-serveur>/access_as_user`). Le serveur MCP voit l'utilisateur (`oid`, `name`) et
`azp` = l'app backend du store ; il ne voit jamais le jeton du store.

La gateway a besoin de cette assertion à chaque appel. Elle a maintenant **trois sources**, essayées dans cet ordre :

```
                         ┌──────────────────────────── assertion (jeton pour l'app backend) ───────────────┐
1. jeton de l'appelant   │ App cliente ──Bearer <jeton Entra pour api://<backend>/<scope>>──▶ gateway       │
   (875b1a7)             │                       utilisé tel quel, pour cette requête seulement            │
2. client MCP            │ VS Code / Claude ──OAuth du store (/oauth/*)──▶ connexion Microsoft via l'app   │──▶ Entra OBO ──▶ jeton du serveur MCP
   (existant)            │                       backend ; refresh token gardé chiffré (oauth_grants)       │
3. site web              │ Navigateur ──connexion au site──▶ le backend échange une fois le jeton du       │
   (84eb13a)             │                       navigateur contre son propre refresh token (provider_sign_ins)
                         └─────────────────────────────────────────────────────────────────────────────────┘
```

Détail dans `ConnectionCredentials.OnBehalfOfAsync`
([ConnectionService.cs](../backend/src/McpStore.Application/Services/ConnectionService.cs)) :

1. jeton déjà obtenu pour ce serveur et cet utilisateur (cache mémoire, jusqu'à 60 s avant expiration) ;
2. **jeton de l'appelant** de la requête gateway en cours, s'il a été émis pour l'app backend, pour le même utilisateur et
   n'a pas expiré ;
3. sinon le refresh token enregistré : celui du client MCP connecté à ce serveur, puis le plus récent entre les clients
   MCP et la connexion au site.
4. Rien de tout ça : `409` « On-Behalf-Of needs your organization sign-in… ». Un refresh token refusé par Entra (expiré,
   révoqué, obtenu par une autre app) : la connexion au site est oubliée et le message demande de se reconnecter
   (`401` pour les clients MCP, qui se reconnectent seuls).

Les jetons d'accès personnels (PAT) n'ont pas de connexion Entra : ils ne peuvent jamais être échangés.

## 2. Applications Azure

| App | Rôle | Ce qu'il faut configurer |
|---|---|---|
| **App navigateur** (SPA) | Connexion au site Angular. | Plateforme *Single-page application*, redirection `http://127.0.0.1:4200/auth/callback/AzureAd`. Permission déléguée sur l'API de l'app backend (le scope de `Scopes`). |
| **App backend** du store | Fait l'OBO, rachète les codes OAuth des clients MCP. | *Expose an API* : URI `api://<backend>`, un scope (ex. `Api.Access`), manifeste `"requestedAccessTokenVersion": 2` (recommandé ; v1 accepté avec `AcceptedAudiences`). Un **secret**. Plateforme *Web* avec la redirection `OAuthServer:CallbackUrl` (ex. `https://127.0.0.1:5443/oauth/callback`). Permission déléguée sur l'API du serveur MCP (`access_as_user`) + **consentement administrateur**. |
| **App du serveur MCP** | Protège le serveur MCP. | *Expose an API* : `api://<serveur>`, scope `access_as_user`, tokens v2. Pas de secret. |
| **App cliente** (facultative) | Appelle la gateway avec son propre jeton. | Client public (pas de secret), redirection `http://127.0.0.1`. Permission déléguée sur le scope de l'app backend, et soit **pré-autorisée** sur l'app backend (*Expose an API → Authorized client applications*, aucun écran de consentement), soit consentement admin / utilisateur. |

Pourquoi la permission va sur l'app backend : c'est elle qui fait l'échange avec son secret. L'app navigateur n'a pas de
secret et ses refresh tokens ne peuvent pas être utilisés par une autre app (erreur `AADSTS7000215`).

Commandes `az` : [samples/EntraMcpServer](../samples/EntraMcpServer/README.md#1-app-registration-once-per-tenant)
(app du serveur et permission du backend) et [samples/GatewayClient](../samples/GatewayClient/README.md#1-app-registration-once-per-tenant)
(app cliente).

## 3. Configuration (`appsettings`)

### API du store — `backend/src/McpStore.Api/appsettings.Development.json` (ignoré par git)

```json
{
  "AuthProviders": {
    "AzureAd": {
      "Enabled": true,
      "Type": "FrontendOidc",
      "TenantId": "<id du tenant>",
      "SpaClientId": "<app navigateur>",
      "ClientId": "<app backend>",
      "ClientSecret": "<secret de l'app backend>",
      "Audience": "<app backend (son id, tokens v2)>",
      "AcceptedAudiences": [ "api://<backend> (seulement si tokens v1 avec un URI personnalisé)" ],
      "Scopes": "openid profile email api://<backend>/<scope>"
    }
  },
  "OAuthServer": {
    "CallbackUrl": "https://127.0.0.1:5443/oauth/callback"
  }
}
```

| Clé | Nouveau / changé | Rôle |
|---|---|---|
| `SpaClientId` | séparé de `ClientId` | App avec laquelle le navigateur se connecte. Doit être **différente** de l'app backend pour l'OBO. |
| `ClientId` | = app backend | App qui fait l'OBO et rachète les codes des clients MCP. C'est elle qui reçoit la permission sur le serveur MCP. |
| `ClientSecret` | requis pour l'OBO | Secret de l'app backend. Jamais journalisé ; à mettre en variable d'environnement / Key Vault en production (`AuthProviders__AzureAd__ClientSecret`). |
| `Audience` | = id de l'app backend | Audience attendue des jetons Entra présentés à l'API (site, gateway). Avec des tokens v2, `aud` est l'id (GUID) de l'app. `api://<id>` est aussi accepté automatiquement (tokens v1). |
| `AcceptedAudiences` | nouveau, facultatif | Audiences supplémentaires. Si l'app backend émet des tokens **v1** (`requestedAccessTokenVersion` vide ou `1`), leur `aud` est l'Application ID URI demandé : mettre ici un URI personnalisé, ex. `["api://mcp-store"]`. Le démarrage avertit s'il manque. |
| `Scopes` | + scope de l'API backend | Le navigateur demande un jeton **pour l'app backend** : c'est l'assertion que le backend échange à la connexion au site. Sans ce scope, *Test connection* ne peut pas faire d'OBO. |
| `OAuthServer:CallbackUrl` | inchangé | Redirection *Web* de l'app backend, utilisée par la connexion Microsoft des clients MCP. |

Aucune clé n'a été ajoutée pour le jeton de l'appelant ni pour l'identification par `oid` : ils utilisent la même
configuration.

### Serveur MCP d'exemple — `samples/EntraMcpServer/appsettings.Development.json` (ignoré par git)

```json
{ "Entra": { "TenantId": "<id du tenant>", "ClientId": "<app du serveur MCP>" } }
```

### App cliente d'exemple — `samples/GatewayClient/appsettings.Development.json` (ignoré par git)

```json
{
  "Entra": {
    "TenantId": "<id du tenant>",
    "ClientId": "<app cliente>",
    "Scope": "api://<backend>/<scope>"
  },
  "GatewayUrl": "http://127.0.0.1:5080/gateway/<slug>/mcp"
}
```

### Dans le store (onglet *Connection* du serveur)

*Act as each user* → méthode **On-Behalf-Of**, scope `api://<serveur>/access_as_user` (ou `api://<serveur>/.default`),
**gateway proxy** activé. *Discover* le propose tout seul quand le serveur publie ses métadonnées Entra.

## 4. Base de données

| Changement | Détail |
|---|---|
| Table `provider_sign_ins` (migration `WebsiteProviderSignIns`, Sqlite et Postgres) | Une ligne par utilisateur et fournisseur : le refresh token de l'app backend obtenu à la connexion au site, **chiffré** (`ISecretProtector`). Supprimée à la déconnexion, quand Entra refuse de la renouveler, ou avec l'utilisateur. Appliquée au démarrage (`Database:MigrateOnStartup`). |
| `users.Issuer` des comptes Entra | L'émetteur du fournisseur (`…/v2.0`) aussi pour les jetons v1 (`sts.windows.net/<tenant>/`) : un seul compte quelle que soit la version. Les comptes créés depuis des jetons v1 sont repris à la connexion suivante. |
| `users.Subject` des comptes Entra | Contient maintenant l'`oid` (identifiant de l'utilisateur dans le tenant, identique pour toutes les apps) au lieu du `sub` (différent pour chaque app, ce qui créait un compte par app). Pas de migration SQL : un compte encore enregistré avec son ancien `sub` est retrouvé par celui-ci à la connexion suivante et passe à l'`oid`, avec ses rôles, serveurs et autorisations. |

Les jetons de l'appelant ne sont **jamais** enregistrés : ils restent en mémoire le temps de la requête.

## 5. API

| Endpoint | Changement |
|---|---|
| `POST /api/auth/{provider}/token` (connexion au site) | Après avoir ouvert la session, garde la connexion Entra pour l'OBO (au mieux : un refus n'empêche jamais la connexion). |
| `POST /api/auth/logout` | **Nouveau.** Oublie la connexion gardée ; appelé par le bouton de déconnexion du site. |
| `/gateway/{slug}/mcp` | Accepte un jeton Entra émis pour l'app backend (vérifié : signature, émetteur, audience = `Audience`, durée de vie) et l'utilise comme assertion OBO pour cette requête. |
| `POST /api/servers/{slug}/connection/test` | Fonctionne avec la connexion au site ; affiche « sign out of the store website and sign in again » quand elle ne peut plus être renouvelée. |

## 6. Code

| Fichier | Rôle |
|---|---|
| [ConnectionService.cs](../backend/src/McpStore.Application/Services/ConnectionService.cs) (`ConnectionCredentials`) | Choix de la source de l'assertion, OBO, cache, messages d'erreur. |
| [GatewayCaller.cs](../backend/src/McpStore.Application/Abstractions/GatewayCaller.cs) | Jeton de l'appelant de la requête gateway en cours (`AsyncLocal`, comme les en-têtes transmis). |
| [GatewayProxy.cs](../backend/src/McpStore.Api/Mcp/GatewayProxy.cs) | Repère un jeton de fournisseur (type `jwt`) et le passe à `GatewayCaller`. |
| [UpstreamIdentity.cs](../backend/src/McpStore.Api/OAuth/UpstreamIdentity.cs) | Appels à Entra : OBO depuis un refresh token, depuis le jeton de l'appelant (`OnBehalfOfCallerAsync`), connexion au site (`WebSignInRefreshTokenAsync`). |
| [ProviderSignIns.cs](../backend/src/McpStore.Application/Services/ProviderSignIns.cs), [ProviderSignInEntity.cs](../backend/src/McpStore.Domain/Entities/ProviderSignInEntity.cs) | Connexion au site gardée pour l'OBO. |
| [ClaimsNormalizer.cs](../backend/src/McpStore.Application/Auth/ClaimsNormalizer.cs), [UserProvisioningService.cs](../backend/src/McpStore.Application/Services/UserProvisioningService.cs) | Identification Entra par `oid`, reprise des anciens comptes. |
| [AuthController.cs](../backend/src/McpStore.Api/Controllers/AuthController.cs) | Garde la connexion au site ; `POST /api/auth/logout`. |
| Tests : `WebsiteSignInTests`, `CallerOnBehalfOfTests`, `ClaimsNormalizerTests`, `UserProvisioningServiceTests` | Avec le fournisseur de développement (aucun appel à Entra). |

## 7. Tester en local

En entreprise, si ça ne marche pas : [on-behalf-of-troubleshooting.md](on-behalf-of-troubleshooting.md) (logs de
diagnostic à activer, vérifications Azure et réseau, codes `AADSTS`).


1. `docker compose up -d db` (ou Docker Desktop), puis l'API (`dotnet run --project backend/src/McpStore.Api`) et le
   site (`cd frontend && npm start`).
2. Lancer le serveur d'exemple : `dotnet run --project samples/EntraMcpServer` (`http://127.0.0.1:5090/mcp`).
3. Le publier dans le store (URL distante `http://127.0.0.1:5090/mcp`), onglet *Connection* → *Discover* → On-Behalf-Of,
   gateway proxy activé.
4. **Depuis le site** : se connecter avec Microsoft, puis *Test connection* sur le serveur.
5. **Depuis l'app cliente** : `dotnet run --project samples/GatewayClient` ; `whoami` affiche votre nom, votre `oid` et
   `clientApplicationId` = l'app backend.
6. **Depuis un client MCP** (VS Code, Claude Code) : ajouter `http://127.0.0.1:5080/gateway/<slug>/mcp` et se connecter
   avec Microsoft.

| Erreur | Cause |
|---|---|
| `AADSTS65001` | Consentement manquant : l'app backend sur le serveur MCP, ou l'app cliente sur l'app backend. |
| `AADSTS7000215` (secret invalide pour l'app navigateur) | Ancienne connexion obtenue par l'app navigateur : se déconnecter du site et se reconnecter. |
| `409 … needs your organization sign-in` | Aucune assertion : se connecter au site, depuis un client MCP, ou appeler avec un jeton pour l'app backend. |
| `401` de la gateway avec un jeton Entra | `aud` ≠ `Audience` : mauvais scope demandé, ou l'app backend émet des tokens v1. |
