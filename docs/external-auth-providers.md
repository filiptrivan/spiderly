# Spiderly External Authentication Providers — Design

> Status: **ALL SLICES DONE + compile-verified.** Slice 4 (consumer migration + docs) complete. This doc reflects the fully-implemented design. Keep it in sync if behavior changes.
>
> **Slice 3a — done.** `GET /api/security/GetExternalProviders` added to `SecurityBaseController` (anonymous, inherited by consumer `SecurityController`s — no template change). Returns `List<ExternalProviderPublicDTO>` ([SpiderlyDTO], in `Spiderly.Security/DTO`). No controller/service ctor ripple: the registry (already injected into `SecurityServiceBase`) gained `GetPublicConfigs()` returning `ExternalProviderPublicInfo` (Shared), built once in its ctor (authority resolved via preset); `SecurityServiceBase.GetExternalProviders()` maps Shared info → the SpiderlyDTO. The consuming app builds clean.
> Spiderly has **no backward-compatibility constraint** (see root `CLAUDE.md`), so the old Google-specific code is deleted outright rather than deprecated.
>
> **Slice 2 split into 2a/2b/2c** (entanglement + a destructive column-drop made one-shot risky):
> - **2a — done, additive only.** `IUserExternalLogin`; `SecurityServiceBase<TUser, TUserExternalLogin>` + `SecurityBaseController<TUser, TRole, TUserExternalLogin>`; `LoginExternal` now resolves by `(Provider, Subject)` and auto-links/creates on verified email (`AuthPolicyOptions.AutoLinkByVerifiedEmail`, default true). `BusinessException` gained an optional `ErrorCode`; `ApiErrorCodes.EmailNotVerified`/`ExternalProviderNotConfigured` added to all 3 mirrors. The consuming app got a scaffolded `UserExternalLogin` (`[SpiderlyEntity]` + class-level `[UIDoNotGenerate]`, unique `(Provider, ProviderKey)`) + migration `20260524154257_AddUserExternalLogin` (table only) applied. Entity gotcha: a non-nullable FK (`UserId`) requires `[Required]` on the `User` navigation or the `SPIDERLY006` diagnostic cascades into missing-Mapper-config errors.
> - **2b — done, destructive.** Removed the bool from `IUser`/`User`; the `ApplicationDbContext` `Ignore()` branch + its `IOptions<ExternalProviderOptions>` ctor params (both) + `ExternalProviderOptions.UseGoogleAsExternalProvider` + the schema entry; deleted the 2 `AuthorizationService` guards (update + insert — there were 2, not 3). Ripples fixed: the app's own DbContext, `MigrationsDbContextFactory`, `TestDbContextFactory` all lost the `ExternalProviderOptions` ctor arg; hand-written Angular `user-details.component.{ts,html}` lost the `showHasLoggedInWithGoogleAsExternalProvider` field/binding/`.disable()`. Migration `20260524155747_DropUserGoogleExternalProviderColumn` (drops the one column) applied.
> - **2c — done, propagation.** Init template (`NetAndAngularFilesGenerator.cs`): User-entity template lost the bool + gained `ExternalLogins`; new `GetUserExternalLoginCsData` emitted as `UserExternalLogin.cs`; DbContext template + its design-time factory lost the `ExternalProviderOptions` ctor arg; `SecurityService<TUser>` → `SecurityService<TUser, TUserExternalLogin>`; `SecurityController`/`AuthorizationService`/DI registrations bumped to the new arity; the 2 AuthorizationService guard strings + the Angular `show…` template bits + the stale translation removed. E2e fixture `User.cs` lost the bool + gained `ExternalLogins`. **Verification note:** `Spiderly.Shared` compiles (the generator's own C#); the real gate is the CI e2e `init→build` job on push.

## Sections

Each section below moved word for word into a file in `external-auth-providers/`, named for its job.

| Section | File | Its job |
|---|---|---|
| Considered and rejected: dropping external-auth handling (2026-06-07) | [why.md](external-auth-providers/why.md) | Why the design exists, the options rejected and the two front-doors it keeps |
| Two acquisition front-doors, one core — *do not collapse to one* | [why.md](external-auth-providers/why.md) | Why the design exists, the options rejected and the two front-doors it keeps |
| Findings — Facebook on the web is standard OIDC (research 2026-06-04, for a consuming app's storefront) | [facebook-oidc.md](external-auth-providers/facebook-oidc.md) | Research: Facebook on the web as standard OIDC |
| Operational lessons (2026-06-10 — stale-binary incident + security re-grill) | [operational-lessons.md](external-auth-providers/operational-lessons.md) | Lessons from running it: the stale-binary incident and the security re-grill |
| Problem | [why.md](external-auth-providers/why.md) | Why the design exists, the options rejected and the two front-doors it keeps |
| Reference: what other frameworks do | [why.md](external-auth-providers/why.md) | Why the design exists, the options rejected and the two front-doors it keeps |
| Core decisions (and the rationale) | [core-decisions.md](external-auth-providers/core-decisions.md) | The design decisions and the sign-in flow they give |
| End-to-end flow | [core-decisions.md](external-auth-providers/core-decisions.md) | The design decisions and the sign-in flow they give |
| What gets deleted | [implementation-history.md](external-auth-providers/implementation-history.md) | What the build deleted and its slices |
| Implementation plan (reviewable slices) | [implementation-history.md](external-auth-providers/implementation-history.md) | What the build deleted and its slices |
