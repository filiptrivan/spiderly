---
name: e2e-testing
description: End-to-end testing a Spiderly app with Playwright — log in via the dev-mode verification-code helper, navigate PrimeNG v19 selector quirks, debug failing CI runs from trace artifacts, and seed/clean test data. Use when writing Playwright tests against a Spiderly app, automating login from tests, debugging selectors that won't match, or pulling trace screenshots from a failed CI run.
---

# E2E Testing

## Logging in from a test (no SMTP needed)

Spiderly's `SendLoginVerificationEmail` endpoint returns the verification code in the response body when its development gate is on (`LoginVerificationEmailSender.SendAsync`). The gate is `IWebHostEnvironment.IsDevelopment() && !emailingService.IsConfigured()` — it's on **only** when the backend runs in the Development environment **and** SMTP is not fully configured. `IsConfigured()` requires all four of `EmailSender.Email`, `EmailSenderPassword`, `SmtpHost`, and `SmtpPort > 0`; if all four are present, the backend does a **real email send** instead — even in Development — and `verificationCode` is absent from the response. So run the test backend with `ASPNETCORE_ENVIRONMENT=Development` and SMTP left unconfigured. That lets a test complete the 2FA flow without ever sending an email.

The two conditions above are the only levers — the gate lives in the internal `LoginVerificationEmailSender`, so you can't override it on your `SecurityService`. To **get** the code in the response (tests, local dev): run with `ASPNETCORE_ENVIRONMENT=Development` and no complete SMTP config. To **turn it off** (production, or any environment that must send real emails): run a non-Development environment, or fully configure SMTP. Without `ASPNETCORE_ENVIRONMENT=Development` the code is never returned, regardless of SMTP config.

### Two endpoints, two helpers — don't mix them

Spiderly ships paired login endpoints. Browser tests and API-only tests need different ones; choosing the wrong one looks like a successful login that mysteriously fails on the next navigation.

| Endpoint | Response body | Cookies set | Use for |
|---|---|---|---|
| `/Security/Login` | `AuthResultDTO` — `{ accessToken, refreshToken }` | none | API-only tests that pass `Authorization: Bearer <token>` |
| `/Security/LoginWithCookies` | `AuthResultWithCookiesDTO` — `{ userId, email, accessTokenExpiresAt }` (**no tokens in body**) | `access_token` + `refresh_token` (HttpOnly) + `AuthResult` (JS-readable) | Browser tests — the admin's bootstrap reads these cookies to restore the session |

The Spiderly admin's session restoration is **cookie-based**: on bootstrap it calls `POST /Security/RefreshTokenWithCookies?browserId=X`, which reads the refresh token from the HttpOnly cookie and uses `browserId` as the binding key. Three things must be true before the first navigation for that call to succeed:

1. Hit `LoginWithCookies` (not `Login`) so the backend issues `Set-Cookie` for the refresh token.
2. Issue it through `page.request` — **not the standalone `request` fixture**. `request` has its own cookie jar that the page does not see; `Set-Cookie` from a `request.post(...)` will never reach the browser.
3. Seed `browser_id` into `localStorage` via `page.addInitScript` so the very first bootstrap call sends `?browserId=e2e-browser` (matching what the cookie was issued for; otherwise the app generates a fresh GUID and the server rejects the refresh).

Reference helpers (the spiderly e2e fixtures themselves use this — `tests/e2e-fixtures/frontend/tests/e2e/helpers/auth.ts`):

```ts
import { APIRequestContext, Page, expect } from '@playwright/test';

// Scaffold default only. The authoritative backend URL is the origin of `apiUrl`
// in Frontend/src/environments/environment.ts (strip the trailing /api); the bound
// port is in Backend/<App>.WebAPI/Properties/launchSettings.json -> applicationUrl.
const API_BASE_URL = 'http://localhost:5000';
const TEST_EMAIL = 'test@e2e.com';
const TEST_BROWSER_ID = 'e2e-browser';

async function sendVerificationCode(request: APIRequestContext): Promise<string> {
  const res = await request.post(`${API_BASE_URL}/api/Security/SendLoginVerificationEmail`, {
    data: { email: TEST_EMAIL, browserId: TEST_BROWSER_ID },
  });
  expect(res.ok()).toBeTruthy();
  const { verificationCode } = await res.json();
  expect(verificationCode).toBeTruthy();
  return verificationCode;
}

// API-only: body tokens, no cookies. Use the Authorization header.
export async function login(request: APIRequestContext): Promise<{ accessToken: string; refreshToken: string }> {
  const verificationCode = await sendVerificationCode(request);
  const res = await request.post(`${API_BASE_URL}/api/Security/Login`, {
    data: { email: TEST_EMAIL, browserId: TEST_BROWSER_ID, verificationCode },
  });
  expect(res.ok()).toBeTruthy();
  const body = await res.json();
  expect(body.accessToken).toBeTruthy();
  return { accessToken: body.accessToken, refreshToken: body.refreshToken };
}

// Browser: cookie session. The unused `_request` param is kept for call-site
// stability — the standalone fixture has the wrong cookie jar; we use page.request.
export async function authenticateBrowser(page: Page, _request: APIRequestContext): Promise<void> {
  // (3) Seed browser_id before any page bootstrap.
  await page.addInitScript((id) => {
    localStorage.setItem('browser_id', id);
  }, TEST_BROWSER_ID);

  // (1) + (2) LoginWithCookies through page.request so Set-Cookie lands in the
  // BrowserContext jar the page uses on subsequent navigations.
  const verificationCode = await sendVerificationCode(page.request);
  const res = await page.request.post(`${API_BASE_URL}/api/Security/LoginWithCookies`, {
    data: { email: TEST_EMAIL, browserId: TEST_BROWSER_ID, verificationCode },
  });
  expect(res.ok()).toBeTruthy();
  // Body is AuthResultWithCookiesDTO — { userId, email, accessTokenExpiresAt }.
  // Tokens are in cookies, not body; don't assert body.accessToken.

  await page.goto('/');
  await page.locator('sidebar-menu').waitFor({ state: 'visible', timeout: 15000 });
}
```

**Anti-pattern that used to "work":** seeding `access_token` / `refresh_token` into `localStorage` and reloading. This stopped working when Spiderly moved the refresh token to an HttpOnly cookie — the localStorage values are ignored on bootstrap, the cookie isn't set, `RefreshTokenWithCookies` returns 401, app redirects to `/login`, every browser test times out on `sidebar-menu`. Symptom-to-cause: if all API tests pass but every UI test times out on `sidebar-menu`, you're on the old token-only path; switch to `LoginWithCookies` + `page.request` + `addInitScript`.

## CORS origin mismatch looks like an auth failure

The backend allows one CORS origin — `Spiderly.Shared:FrontendUrl` in `appsettings.json` (default `:4200`). If the admin is served on a different port, the browser blocks every API call as `status 0`, which surfaces as a **"Connection Lost"** toast + redirect to `/login` — looking like an auth failure. If the API login helper works but the browser session bounces to `/login`, check the served port matches `FrontendUrl` before suspecting tokens or roles.

## PrimeNG v19 selector pitfalls

Spiderly's admin UI is built on PrimeNG v19. A few selectors that look obvious from the docs do not work — match what's actually rendered.

- **Operator dropdown is `<p-select>`, not `<p-dropdown>`** — PrimeNG renamed Dropdown to Select in v19. Spiderly's `<spiderly-dropdown>` wraps `<p-select>` internally.

## Driving the filter bar

Filtering is the chip bar above the table (a `spiderly-data-table` given a filter store), addressed by spiderly's own `data-testid`s — stable by contract, unlike PrimeNG's classes: `add-filter` (the `+ Filter` button; its popover teleports to `document.body`), `add-filter-option` (one filter, matched by label), `filter-editor` (the editor row), `filter-editor-operator` (the operator picker's trigger; its option list is PrimeNG-rendered in a teleported overlay, matched by label), `filter-editor-value` (the editor's value control, whatever its kind draws — input, checkbox, datepicker, multiselect), `filter-editor-apply` (every kind commits through it), `filter-chip`, `filter-chip-remove`, `filter-bar-clear` (renders only while something is applied), `filter-bar-count`, `sort-chip`. The flow is always open → draft → Apply; a draft reaches nothing until Apply, and each Apply re-queries, so await the paginated-list response per commit rather than stacking them.

- **Operator option labels are transloco output** (`'More than'`, `'Less than'`), not `MatchModeCodes` keys. They are Spiderly's own strings, so match Playwright selectors against the value in `node_modules/spiderly/i18n/en.json`, or in your `src/assets/i18n/spiderly/<lang>.json` for the locale your test runs under. Which operators a filter offers is the store declaration's `operators` (or the kind's full list).
- **The boolean editor is a binary `<p-checkbox>`** starting unchecked: one click drafts `true`, a second drafts `false`; commit with Apply.
- **Applied filters persist under `` `${stateKey}:filters` ``** (the store snapshot: `{ id: { operator, value } }` on the wire vocabulary — `'contains'`, `'greaterThan'`, …); sort and pagination stay in PrimeNG's own blob under `` `${stateKey}` ``. Assert each in its own key. **On a table with `[views]` the filters key always carries the active view segment** — `` `${stateKey}:${viewId}:filters` ``, where the active view restores from `` `${stateKey}:view` `` and seeds from the FIRST view only when nothing is stored — so a bare `:filters` key never exists there.

## Test data: seed and clean

Tests should own their data. Two patterns:

- **Per-suite seed in `beforeAll` / cleanup in `afterAll`** — when multiple tests in the same `describe` reuse the same fixtures.
- **In-test seed + describe-scoped cleanup array + `afterAll`** — when only one test needs the data. Track inserted IDs in an array and tear them down at the end.

Always use `Promise.all` for seed and cleanup batches. Sequential 40× HTTP round-trips noticeably slow CI; the database has no problem with the concurrency.

## Generated lists ship with the Id column and an Id filter only

`spiderly add-new-entity` produces a list component with a single numeric Id column, a filter store declaring just the `id` filter, and Details/Delete actions. If your test needs to drive text/boolean filters, you have two options:

1. **Extend the list component** in your app — add the columns and the matching store entries (`textFilter`, `numberFilter`, `booleanFilter`, `dateFilter`) for what you want to filter on. The bar then offers them under `+ Filter`.
2. **Drive filtering through the API directly** — call the paginated-list endpoint with a `FilterDTO` payload and assert on the response, skipping the UI. Faster, less brittle, but doesn't exercise the store-config code path.

## Debugging a failing Playwright test in CI

When a selector times out the failure log rarely shows enough context. Pull the trace artifact and look at the last screenshot — it reveals whether the element is missing, off-screen, occluded, or labeled differently than expected.

```bash
gh run download <run-id> --dir /tmp/ci-<run-id>
cd /tmp/ci-<run-id>/playwright-report/data
for z in *.zip; do unzip -o -d /tmp/traces/"${z%.zip}" "$z"; done
# Find the trace folder for the failing test (replace <spec-file>:<line>):
for d in /tmp/traces/*/; do grep -lc "<spec-file>:<line>" "$d"*.trace 2>/dev/null | head -1; done
# View the last screenshot in that folder:
ls /tmp/traces/<picked>/resources/ | grep jpeg | sort | tail -1
```
