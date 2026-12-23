# External authentication providers: why the design exists

The numbered decisions ("decision 3") are in [core-decisions.md](core-decisions.md) → "Core decisions (and the rationale)". The index: [../external-auth-providers.md](../external-auth-providers.md).

## Considered and rejected: dropping external-auth handling (2026-06-07)

Briefly weighed pulling external-provider handling out of Spiderly entirely, motivated by "different consumers prefer different sign-in UX (popup vs full-page redirect)." **Rejected.** Popup-vs-redirect is an *acquisition-layer* concern — *how* the browser obtains the token/code — and it does **not** touch the security core (token signature/iss/aud/exp/nonce validation, JWKS rotation, `(provider, subject)` linking, the `email_verified` takeover gate, provisioning, session issuance). That core is the expensive, dangerous-to-hand-roll part, and **no mature framework** (ASP.NET Identity, NextAuth, Spring Security, Supabase) offloads it onto the app developer — see the reference table below. So the core stays framework-owned.

Acquisition-UX flexibility is **deferred** until a real second consumer needs it: at that point it's a thin seam addition (a third way to deliver a token/code to the **same** endpoints), not an engine change. Direction: ship **one** default acquisition mechanism (the server-side redirect code flow — the only one that works generically for confidential clients), keep it overridable via the decision-12 control ladder, and do **not** bless N mechanisms inside the framework. The earlier reason the question even arose ("we install Google/Facebook packages") was already false: there are no per-provider packages — Google/Facebook are pure config over `GenericOidcExternalAuthProvider`.

## Two acquisition front-doors, one core — *do not collapse to one*

External login deliberately has **two token-acquisition mechanisms**. They are **not** redundant and neither supersedes the other; they share a single validation + linking + session core (`IExternalAuthProviderRegistry` → `ResolveExternalUser` → cookie session). Only *how the id token is obtained* differs.

| Surface | Mechanism | Endpoints | Why this one |
|---|---|---|---|
| **Admin** (Angular) | Server-side OAuth **code flow** (B2) | `ExternalLoginChallenge` / `ExternalLoginCallback` | Must support **arbitrary, config-driven OIDC providers**, including confidential / enterprise IdPs (Entra, Okta, Keycloak). A browser code+PKCE flow is impossible for Google's *confidential* web client (no `client_secret` in the browser), and GIS is Google-only — so only a backend-owned code flow is both generic **and** works for confidential clients. |
| **Storefront** (Next.js) | Google Identity Services **id token** | `LoginExternal` / `LoginExternalWithCookies` | Only needs Google → GIS hands the browser an id token directly (no `client_secret`), with One-Tap UX a full-page redirect can't match. |

**Consequences for anyone tempted to delete code:**

- `LoginExternal` / `LoginExternalWithCookies` are **live and load-bearing** — the storefront's customer Google login depends on `LoginExternalWithCookies`. They are *not* "superseded by B2"; the `FINAL DIRECTION` note below describes the **admin's** migration only.
- The two paths are kept at **security parity**: B2 binds a server-issued nonce (the state cookie); the id-token path does too via `GetExternalLoginNonce` — a server-issued nonce in a Data-Protection-signed HttpOnly cookie, echoed into the id token (`initialize({ nonce })`) and checked against the cookie on login, single-use. Don't add a third path at a lower posture, and don't drop the nonce from either.
- `IExternalAuthProvider` (validation) and `ResolveExternalUser` (linking/provisioning) are **mechanism-agnostic** — a future provider or flow plugs into the same seam. If needs change, add behind the seam; don't fork a parallel core.

## Problem

A Spiderly app needs to let users sign in with external identity providers. Spiderly ships **Google** built-in, but consumers must be able to **add their own provider** (Microsoft/Entra, Auth0, Keycloak, a corporate SSO, …) **without forking the framework**.

Today everything is hard-coded to Google through every layer:

- `ExternalProviderOptions { UseGoogleAsExternalProvider, GoogleClientId }` — flat, Google-specific config.
- `ExternalProviderCodes` enum (`None`, `Google`) — **defined but effectively unused**.
- `ExternalProviderDTO { IdToken, BrowserId }` — the `Provider` field is **commented out** ("we only have Google").
- `IUser.HasLoggedInWithGoogleAsExternalProvider` — a **per-provider boolean on the user**; `ApplicationDbContext` conditionally `Ignore()`s the column.
- `SecurityServiceBase.LoginExternal` — validates via `Google.Apis.Auth` and matches the user **by email only**, with no provider branching.
- Angular: `createFakeGoogleWrapper()` renders a hidden Google Identity Services button off-screen and clicks it programmatically; `config.service.base.ts` carries `GoogleClientId` + `showGoogleAuth`.

Two things here are what *no* mature framework does: identity modeled as a **per-provider bool**, and account linking **by email**. This design replaces both and inverts the Google hard-coding into an open extension seam.

## Reference: what other frameworks do

| Framework | Adding a provider | Identity storage | Token acquisition |
|---|---|---|---|
| ASP.NET Core Identity | `.AddGoogle()` / generic `.AddOpenIdConnect()` handler | `AspNetUserLogins (LoginProvider, ProviderKey, UserId)` — by **subject** | server redirect/code flow |
| Auth.js / NextAuth | ~80 built-ins = config presets over a generic OIDC engine | `Account (provider, providerAccountId)` | code flow (also id_token) |
| Spring Security | `ClientRegistration` config + `CommonOAuth2Provider` presets | linked-accounts table by subject | code flow |
| Supabase / GoTrue | enable provider in config | `identities (provider, provider_id)` | code flow |
| Laravel Socialite / OmniAuth / allauth | drivers/strategies over a reusable OAuth2 base | `social_accounts (provider, uid)` | code flow |

**Universal across all of them:** (1) a linking table keyed by `(provider, subject)`, never a bool, never email; (2) a reusable OIDC/OAuth engine with per-provider code reduced to a thin preset/config. The "give consumers an interface and let them validate tokens themselves" model is shipped by *no* mature framework.
