# External authentication providers: what the build deleted and its slices

The numbered decisions ("decision 3") are in [core-decisions.md](core-decisions.md) → "Core decisions (and the rationale)". The index: [../external-auth-providers.md](../external-auth-providers.md).

## What gets deleted

- `Spiderly.Shared/Enums/ExternalProviderCodes.cs`
- `ExternalProviderOptions.UseGoogleAsExternalProvider` and `.GoogleClientId`
- `IUser.HasLoggedInWithGoogleAsExternalProvider` + the `ApplicationDbContext` `Ignore()` branch
- The `Google.Apis.Auth` package reference + `ValidateGoogleToken`
- `createFakeGoogleWrapper()` and the GIS-specific Google button
- `config.service.base.ts` `GoogleClientId` / `showGoogleAuth`
- `IconUrl` from `ExternalProviderConfig`, `ExternalProviderPublicInfo`, `ExternalProviderPublicDTO`, and `GetExternalProviders` projection — icon presentation moved entirely to the frontend
- The monolithic `AuthComponent` — replaced by `AuthCardComponent` + `ExternalLoginComponent` (see decision 12)

## Implementation plan (reviewable slices)

Sliced per the "break big tasks" preference — pause for review between slices.

**Slice 1 — Backend abstraction (no behavior change to data model yet).**
`IExternalAuthProvider` + `ExternalIdentity`; `GenericOidcExternalAuthProvider` (discovery + JWKS via `Microsoft.IdentityModel.*`); preset registry; new `ExternalProviders` config list + `ValidateOnStart`; keyed registry + DI registration; `ExternalProviderDTO` gains `Provider`. Delete `ExternalProviderCodes`, the flat options, and `Google.Apis.Auth`. Rewire `LoginExternal` to resolve via the registry. (Temporarily keep email-matching to isolate the change.)

**Slice 2 — Identity model + scaffolding.**
`IUserExternalLogin`; thread `TUserExternalLogin` through `SecurityServiceBase`/`SecurityBaseController`; implement login resolution by `(Provider, Subject)` with the decision-7 provisioning rules + `AutoLinkByVerifiedEmail`. Delete `HasLoggedInWithGoogleAsExternalProvider` from `IUser` + the DbContext `Ignore()`. Emit the scaffolded `UserExternalLogin` entity from `spiderly init` (`NetAndAngularFilesGenerator.cs`) and **update the e2e fixture** (init-template drift: `CODING_STANDARDS.md` → "Init template drift"). New `ApiErrorCodes` (`EmailNotVerified`, `ExternalProviderNotConfigured`) mirrored across the three contract files.

**Slice 3 — Config endpoint + frontend.**
`GET /api/security/external-providers` (returns `{ code, authority, clientId, label }` — no `IconUrl`). Replace `createFakeGoogleWrapper`/Google button with `ExternalLoginComponent` (config-driven button list from the providers endpoint); collapse `config.service.base.ts` flags into the fetched list. `AuthComponent` deleted and split into `AuthCardComponent` + `ExternalLoginComponent`. `LoginComponent`/`app-login` renamed to `SpiderlyLoginComponent`/`spiderly-login`. Provider icon moved to the frontend via `DEFAULT_EXTERNAL_PROVIDER_ICONS` + `providerIcons` input. See decision 12 for the full component design.

**Slice 4 — Consumer migration + docs.**
The consuming app: scaffold `UserExternalLogin`, migration to drop the bool column (+ its `WithGoogleAsExternalProviderColumn` migration) and add the table (trivial — migrations get squashed pre-prod). Its admin routes `/login` to a thin Level 1.5 wrapper that passes `{ google: 'assets/icons/google.svg' }` to `<spiderly-login>`. Remove `IconUrl` from backend `appsettings.json`. Storefront login UI onto the providers endpoint. Update `spiderly-website` docs (required for public-API changes).
