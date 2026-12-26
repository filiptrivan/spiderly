# External authentication providers: core decisions and the sign-in flow

The index: [../external-auth-providers.md](../external-auth-providers.md).

## Core decisions (and the rationale)

1. **Validation model: stateless backend id_token validation** (kept from today, not switched to server-side code flow). The browser obtains the id_token; the backend never owns a redirect/callback endpoint. This is SPA/storefront-friendly and is where the "config-only provider" goal is cleanest.

2. **Uniform provider abstraction — one interface, built-ins are instances of it.**
   - Contract: `IExternalAuthProvider { string Code; Task<ExternalIdentity> ValidateAsync(string idToken); }`
   - Result: `ExternalIdentity { string Provider; string Subject; string Email; bool EmailVerified; string Name; }`
   - Spiderly ships a `GenericOidcExternalAuthProvider` that validates **any** OIDC id_token from `{ authority, clientId }` config, using `Microsoft.IdentityModel.*` (`ConfigurationManager<OpenIdConnectConfiguration>` for discovery + cached/rotated JWKS). **`Google.Apis.Auth` is deleted** — Google is just a standard OIDC provider.
   - Built-ins (`"google"`, `"microsoft"`) are **instances of the generic provider**, auto-registered per config entry. A consumer adding a standard provider does it with **pure config**. A non-OIDC oddball (Apple's JWT-client-secret, Facebook's `debug_token`) registers their **own** `IExternalAuthProvider` keyed by the same code, which **shadows** the generic one.
   - **Single resolution path:** `registry[providerCode].ValidateAsync(idToken)`. No two-path branching; overriding a built-in is just registering your own impl for its code. (This is the NextAuth / ASP.NET-scheme shape.)

3. **Provider identity is a string code, not an enum.** A compile-time enum can't be extended by a consumer without editing the framework — directly contradicting "add their own." The `ExternalProviderCodes` enum is **deleted**; `Provider` is a string everywhere (DTO, config, the linking table). Tradeoff: typos are runtime config errors, not build errors — mitigated by `ValidateOnStart` rejecting unknown/duplicate codes at boot.

4. **Config is a keyed list + a preset registry**, replacing the flat Google-specific options.
   ```jsonc
   "ExternalProviders": [
     { "Code": "google",    "ClientId": "..." },                               // authority from preset
     { "Code": "microsoft", "Authority": "https://login.microsoftonline.com/<tenant>/v2.0", "ClientId": "..." }
   ]
   ```
   - A small **preset registry** auto-fills well-known authorities (`Code:"google"` → `https://accounts.google.com`), à la Spring's `CommonOAuth2Provider`. Consumers supply `Authority` inline for anything not presetted.
   - `ExternalProviderOptions.{UseGoogleAsExternalProvider, GoogleClientId}` are **deleted** (`UseGoogleAsExternalProvider` only existed to toggle the bool column, which is gone).

5. **Identity persistence: a scaffolded, consumer-owned linking table** — the per-provider bool and email-only matching are **deleted**.
   - New interface `IUserExternalLogin { long UserId; string Provider; string ProviderKey; }` (`ProviderKey` = the provider's stable `sub`/subject).
   - The concrete `UserExternalLogin` entity is **scaffolded into the consumer** by `spiderly init` — same path as `User`/`Role`/`Permission` — as `[SpiderlyEntity]` + `[UIDoNotGenerate]` (no auto CRUD pages; a hand-edited `ProviderKey` would be a footgun). Linked providers surface **read-only on the User detail page**.
   - Unique index on `(Provider, ProviderKey)`. One user → many external logins (Google *and* Microsoft).
   - **Why scaffolded (not framework-owned):** consistent with how Spiderly already treats the security model; the consumer can add columns (`LinkedAt`, `LastUsedAt`, provider email for display). **Cost:** the framework can't reference the concrete table, so it operates on it abstractly — see decision 6.

6. **A second generic type parameter threads the linking table through the security layer** (the price of decision 5, exactly as ASP.NET Identity's `UserStore<TUser, TRole, …, TUserLogin, …>` pays it):
   - `SecurityServiceBase<TUser, TUserExternalLogin>` (calls `_context.DbSet<TUserExternalLogin>()`).
   - `SecurityBaseController<TUser, TRole, TUserExternalLogin>` (there is already a `TRole`, so this is consistent, not novel).

7. **Login resolution & provisioning — UX-first, one guardrail.** Given a validated `(Provider, Subject, Email, EmailVerified)`:
   1. `(Provider, Subject)` already linked → log in. *(always unambiguous)*
   2. Not linked, `EmailVerified == true`, a user with that email exists → **auto-link** (write the `UserExternalLogin` row), **no interstitial, no prior sign-in required**.
   3. Not linked, verified, no such user → **create**, subject to the existing `OnlyAdminCanAddUsers` policy.
   4. `EmailVerified != true` → **reject**.
   - Toggle `AutoLinkByVerifiedEmail` (default `true`) so an app that later adds password login can tighten to explicit-authenticated linking.
   - **Rationale:** Spiderly login is **passwordless email-code**, so controlling the email address already grants full account access. Auto-linking on a *verified* email therefore grants an attacker **nothing they couldn't get via an email code** — the strict "authenticated linking" ceremony (ASP.NET/NextAuth) protects *password* accounts, which Spiderly doesn't have. The `email_verified` gate is the real and sufficient control, and it's **invisible to legitimate users** (Google/Microsoft always return `email_verified == true`); it only fires for a misconfigured/custom IdP — exactly the takeover case. So it costs zero UX and closes the one genuine hole. Dropping it was explicitly rejected.

8. **DTO carries the provider code.** `ExternalProviderDTO { Provider, IdToken, BrowserId }` — the previously-dead `Provider` field is revived as the routing key the backend uses to select the validator.

> **FINAL DIRECTION (slice 3): B2 server-side code flow + migrate the admin to HttpOnly-cookie sessions.** The admin's `localStorage`/Bearer JWT session is treated as tech debt (XSS-exfiltratable) and replaced with the framework's existing **cookie** auth (HttpOnly, what the storefront already uses) — so B2's server redirect lands cleanly with no token-handoff hack. **ALL THREE SLICES DONE + compile-verified (lib `ng build` ✓, a consuming admin's `ng build` ✓ via local link, backend ✓). Runtime-test pending.** Slice 2 (admin → cookie sessions): rewrote lib `AuthServiceBase` to cookie mode (`loginWithCookies`/`refreshTokenWithCookies`/`logoutWithCookies`, no localStorage tokens, timer via `accessTokenExpiresAt`, `clearSession()` on 401, app-init refresh restores session); `jwtInterceptor` → `withCredentials`; removed `angular-auth-oidc-client` everywhere (lib/consuming app/template/package.jsons), reverted `app.config`/`auth.service`/`AppComponent`. Slice 3: provider button → full-page navigate to `ExternalLoginChallenge`. Backend was already cookie-ready (`OnMessageReceived` reads JWT from cookie, `AuthGuard` cookie-aware, CORS `.AllowCredentials()`), so slice 2 was frontend-only.
> **Slice-1 (backend B2) DONE + compile-verified** (`ExternalAuthCodeFlow` helper in Spiderly.Shared = discovery + authorize-URL + code→token exchange; `SecurityServiceBase.BeginExternalLoginAsync`/`CompleteExternalLoginAsync` = state/nonce/PKCE via `IDataProtector`, reuse `ResolveExternalUser` + cookie issuance; `SecurityBaseController.ExternalLoginChallenge`/`ExternalLoginCallback`; `ExternalProviderConfig` gained `ClientSecret`+`Scopes`; registered `ExternalAuthCodeFlow` singleton; template `SecurityService` ctor + appsettings updated). **Open: client_secret in local config, register the BACKEND callback redirect_uri in Google Console, open-redirect guard on returnUrl (TODO in code), slices 2+3.** Three slices: (1) backend B2 endpoints (`ExternalLoginChallenge`/`ExternalLoginCallback`, code→token exchange with `client_secret`, reuse generic-OIDC validation + `ResolveExternalUser`, issue **cookie** session; state/nonce/PKCE in a Data-Protection-signed cookie); (2) migrate **all** admin login (email-code included) to cookie endpoints (`LoginWithCookies`/`RefreshTokenWithCookies`/`LogoutWithCookies`, `withCredentials`, drop localStorage + Bearer interceptor, CORS `AllowCredentials`); (3) external button → navigate to the challenge URL. **The `angular-auth-oidc-client` + popup work from the earlier 3b attempt is removed.** B1 (JSON `AuthResult` → localStorage) was considered and rejected by the user as preserving the localStorage tech debt.

> **(earlier, superseded) switched to server-side code flow (Option B2).** The "browser obtains the id_token via a generic OIDC client" premise **failed for Google**: Google "Web application" OAuth clients are *confidential* — the token endpoint requires `client_secret` even with PKCE (`error: "client_secret is missing"`), and Google has no public-SPA client type. So the browser cannot complete a code/PKCE exchange. Decision: **the backend owns the whole OAuth dance** (ASP.NET `.AddGoogle()`-style). Frontend `angular-auth-oidc-client` + popup are **removed**; the provider button just navigates to a backend challenge URL. Backend gains `ExternalLoginChallenge` + `ExternalLoginCallback` endpoints, does the code→token exchange with `client_secret` (server-side), validates the id_token (reusing the generic OIDC validator), then `ResolveExternalUser` + cookie session (all reused from slices 1–2). `redirect_uri` is now the **backend callback**, re-registered in Google Console. The old decisions 9–11 below are superseded for the *acquisition* mechanism; the *validation + linking* (1–8) stand.

9. **(SUPERSEDED by B2 — kept for history) Frontend: a generic browser OIDC client, config-driven** (Angular admin; the Next.js storefront reuses the same API contract and providers endpoint).
   - Replace `createFakeGoogleWrapper` + the GIS-specific button with a generic OIDC client doing **Authorization Code + PKCE + nonce**. Configured by the same `{ authority, clientId }`, it works for any OIDC provider; it hands back an id_token that the SPA POSTs to `loginExternal`. The **backend stays a stateless id_token validator** — the *browser* does the redirect/callback.
   - **Why (A) generic client over (B) per-provider JS SDKs:** symmetry with the backend — "add a provider = config" holds on *both* ends. The cost is losing Google's One-Tap nicety and adding a frontend dependency; accepted.
   - **Library (revised during slice 3): the Angular admin uses `angular-auth-oidc-client`** (Angular-native, OpenID-certified — handles DI, callback route, and silent renew), not the framework-agnostic `oidc-client-ts` named earlier. The admin and storefront never share this code, so the "one library across both" point for `oidc-client-ts` is weak; the Angular-native lib makes the admin smaller/idiomatic. The **storefront (slice 4)** picks its own React-native OIDC approach. Provider configs load **dynamically from `GetExternalProviders`** (`angular-auth-oidc-client`'s `StsConfigHttpLoader`), so adding a provider stays backend-config-only. The admin's current **`@abacritt/angularx-social-login` dependency is removed**.

10. **Config delivery: a public providers endpoint** — `GET /api/security/external-providers` returns the enabled providers' **public** config `[{ code, authority, clientId, label }]`. Backend is the single source of truth for which providers are enabled and their OIDC identity config; both frontends fetch it at startup and render buttons dynamically. `clientId`/`authority` are public by OIDC design, so exposure is fine (this is what NextAuth's `/api/auth/providers` does). `config.service.base.ts`'s `GoogleClientId`/`showGoogleAuth` collapse into this fetched list. Chosen over build-time frontend config to avoid the config living in three places and drifting. **`IconUrl` is NOT part of this endpoint** — icon resolution is purely frontend, mapped by provider `code` (see decision 12).

11. **Replay protection: baseline + nonce, no replay cache.** TLS + strict `exp`/`aud`/`iss` validation, plus **nonce** binding (the SPA generates a one-time value, the provider echoes it into the id_token, the backend verifies the echo — defeats token injection/replay across contexts). `oidc-client-ts` handles the nonce plumbing, so it's near-free. A stateful single-use/`jti` cache (Redis) was deliberately **not** added — marginal gain over short-lived-token + TLS + nonce, and it adds infrastructure to an otherwise stateless validator. Can be added later behind the same `IExternalAuthProvider` seam if a consumer needs it.

12. **Provider icon lives on the frontend, mapped by `code`.** `IconUrl` is removed from the backend config, DTO, and endpoint (it was pure presentation — no stable URL contract, leaks referrer to third-party CDNs, needs a CSP allowance, breaks offline). The Angular lib ships `DEFAULT_EXTERNAL_PROVIDER_ICONS: Record<string, string>` (Google "G" mark as an inline `data:` URI — no network, no CSP, works offline). `ExternalLoginComponent` exposes `@Input() providerIcons: Record<string, string>` for per-code overrides; `iconFor(code)` resolves `providerIcons[code] ?? DEFAULT_EXTERNAL_PROVIDER_ICONS[code]`. When neither map has the code, the button renders label-only. `SpiderlyLoginComponent` forwards `providerIcons` down to `<spiderly-external-login>`.

    **Frontend component split** — the monolithic `AuthComponent` is **deleted** and replaced with three single-responsibility components:

    | Component | Selector | Responsibility |
    |---|---|---|
    | `AuthCardComponent` | `spiderly-auth-card` | Presentational shell: gradient card + logo/branding + content slots (`[auth-logo]` with fallback, default `<ng-content>`, `[auth-footer]`). Self-brands; no output back-channel. |
    | `ExternalLoginComponent` | `spiderly-external-login` | Fetches enabled providers, renders "or" separator + provider buttons, resolves icons via `iconFor()`, initiates the challenge redirect. Owns `@Input() providerIcons`. |
    | `SpiderlyLoginComponent` | `spiderly-login` | Page / route target (renamed from `LoginComponent`/`app-login`). Owns the email form + send-verification logic. Composes `<spiderly-auth-card>` + inline email form + `<spiderly-external-login>`. Exposes `@Input() providerIcons`, forwarded to `<spiderly-external-login>`. |

    **Consumer control levels:**

    | Level | How |
    |---|---|
    | 1 | Route directly to `SpiderlyLoginComponent` (`spiderly-login`). Built-in default icons, zero config. |
    | 1.5 | Thin app-owned wrapper renders `<spiderly-login [providerIcons]="…">` — overrides icons without touching lib internals. |
    | 2 | Compose a custom page from `<spiderly-auth-card>` + `<spiderly-external-login [providerIcons]>` + your own form/layout. |
    | 3 | Use `[auth-logo]` / `[auth-footer]` content slots on `<spiderly-auth-card>` directly (requires Level 2 — composing the card yourself). |

    **Slot caveat (important):** The `[auth-logo]` and `[auth-footer]` named slots live on `AuthCardComponent` and are available when you compose `<spiderly-auth-card>` directly (Level 2). The default `SpiderlyLoginComponent` page does **not** forward them — Angular has no native mechanism to re-project named content slots through an intermediate component. Logo/footer customization therefore requires composing `<spiderly-auth-card>` yourself.

## End-to-end flow

### Admin (Angular — server-side code flow, B2)

1. `ExternalLoginComponent` fetches `GET /api/security/GetExternalProviders` → renders a button per enabled provider (icon resolved from `providerIcons` or `DEFAULT_EXTERNAL_PROVIDER_ICONS`).
2. User clicks one → browser navigates to `GET /api/Security/ExternalLoginChallenge?provider=<code>&returnUrl=<url>&browserId=<id>`.
3. Backend redirects to the provider's authorization endpoint (state + nonce + PKCE stored in a Data-Protection-signed cookie).
4. Provider redirects to `GET /api/Security/ExternalLoginCallback` with the authorization code.
5. Backend exchanges the code for tokens (`client_secret` is server-side), validates the id_token via the generic OIDC validator, resolves/provisions the user via `ResolveExternalUser` (decision 7), issues an HttpOnly-cookie session.
6. Backend redirects to `returnUrl` (the admin frontend); the SPA picks up the session from the cookie.

### Storefront (Next.js — GIS id-token path, for Google only)

1. SPA fetches `GET /api/security/GetExternalProviders` → renders Google One-Tap / button via GIS.
2. GIS hands the browser an id_token directly.
3. SPA POSTs `ExternalProviderDTO { Provider, IdToken, BrowserId }` to `LoginExternalWithCookies`.
4. Backend: `registry[Provider].ValidateAsync(idToken)` → `ExternalIdentity` (validates signature/iss/aud/exp/nonce).
5. Resolve/provision per decision 7 (link by subject; auto-link/create on verified email).
6. Issue HttpOnly-cookie session.
