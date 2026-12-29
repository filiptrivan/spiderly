import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import { test, expect } from '@playwright/test';
import { login, authenticateBrowser, API_BASE_URL } from '../helpers/auth';
import { BasePage } from '../page-objects/base-page';

const mp4Fixture = readFileSync(join(__dirname, '..', 'fixtures', 'test.mp4'));

// Shared SaveProduct body — used by beforeAll's seed and by the "should
// create" test. Single source of truth so a Product schema change lands once.
const TEST_PRODUCT_BODY = {
  productDTO: {
    name: 'E2E Test Product',
    description: 'Created by Playwright E2E test',
    price: 99.99,
    stock: 100,
    isActive: true,
  },
};

test.describe('Product CRUD Operations', () => {
  let accessToken: string;
  let productId: number;
  const tableTestSeedIds: number[] = [];

  test.beforeAll(async ({ request }) => {
    const tokens = await login(request);
    accessToken = tokens.accessToken;

    // Pre-seed product so productId survives Playwright retries — same
    // rationale as project-crud.spec.ts beforeAll: an id set in a regular
    // test() doesn't always survive a retry, and the `if (!productId)
    // test.skip()` guards then silently masquerade consistent failures as
    // "flaky" with CI exit 0.
    const seedResponse = await request.put(
      `${API_BASE_URL}/api/Product/SaveProduct`,
      { headers: { Authorization: `Bearer ${accessToken}` }, data: TEST_PRODUCT_BODY }
    );
    expect(seedResponse.ok()).toBeTruthy();
    productId = (await seedResponse.json()).productDTO.id;
  });

  test('should create a new product via API', async ({ request }) => {
    const response = await request.put(
      `${API_BASE_URL}/api/Product/SaveProduct`,
      { headers: { Authorization: `Bearer ${accessToken}` }, data: TEST_PRODUCT_BODY }
    );
    expect(response.ok()).toBeTruthy();
    const result = await response.json();
    expect(result.productDTO.id).toBeDefined();
    expect(result.productDTO.name).toBe(TEST_PRODUCT_BODY.productDTO.name);
    productId = result.productDTO.id;
  });

  test('should retrieve product via API', async ({ request }) => {
    const response = await request.get(
      `${API_BASE_URL}/api/Product/GetProductList`,
      { headers: { Authorization: `Bearer ${accessToken}` } }
    );
    expect(response.ok()).toBeTruthy();
    const products = await response.json();
    expect(Array.isArray(products)).toBeTruthy();
  });

  test('should load the application homepage', async ({ page, request }) => {
    await authenticateBrowser(page, request);
    await expect(page).not.toHaveURL(/.*login.*/);
  });

  test('should navigate to product list page', async ({ page, request }) => {
    await authenticateBrowser(page, request);
    const productLink = page.locator('a[href="/product-list"]');
    await expect(productLink).toBeVisible({ timeout: 10000 });
    await productLink.click();
    await page.waitForURL('**/product-list**');
  });

  test('should update product via API', async ({ request }) => {
    const response = await request.put(
      `${API_BASE_URL}/api/Product/SaveProduct`,
      {
        headers: { Authorization: `Bearer ${accessToken}` },
        data: {
          productDTO: {
            id: productId,
            name: 'Updated E2E Product',
            description: 'Updated by E2E test',
            price: 149.99,
            stock: 50,
            isActive: true,
          },
        },
      }
    );
    expect(response.ok()).toBeTruthy();
  });

  test('a save payload never writes a server-owned property or link', async ({ request }) => {
    const response = await request.put(
      `${API_BASE_URL}/api/Product/SaveProduct`,
      {
        headers: { Authorization: `Bearer ${accessToken}` },
        data: { productDTO: { ...TEST_PRODUCT_BODY.productDTO, lastViewedAt: '2001-02-03T04:05:06Z', suggestedCategoryId: 1 } },
      }
    );
    expect(response.ok()).toBeTruthy();
    // A null property may be left out of the JSON, so undefined also means "not written".
    const { productDTO } = await response.json();
    expect(productDTO.lastViewedAt ?? null).toBeNull();
    expect(productDTO.suggestedCategoryId ?? null).toBeNull();
  });

  test('should upload video/mp4 to VideoUrl via API', async ({ request }) => {
    const response = await request.post(
      `${API_BASE_URL}/api/Product/UploadVideoUrlForProduct`,
      {
        headers: { Authorization: `Bearer ${accessToken}` },
        multipart: {
          file: { name: 'test.mp4', mimeType: 'video/mp4', buffer: mp4Fixture },
        },
      }
    );
    expect(response.ok()).toBeTruthy();
    // The upload answers { url, width, height }; a video has no width or height.
    const uploaded = await response.json();
    expect(uploaded.url).toMatch(/\/[0-9a-f]{16}\.mp4$/);
    expect(uploaded.width ?? null).toBeNull();
  });

  test('should reject PNG content when Content-Type claims video/mp4', async ({ request }) => {
    // Valid PNG header sent with Content-Type: video/mp4 — declared type is in
    // [AcceptedFileTypes] but magic bytes disagree, so the content check must reject.
    const pngBytes = Buffer.from([
      0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a,
      0x00, 0x00, 0x00, 0x0d, 0x49, 0x48, 0x44, 0x52,
    ]);

    const response = await request.post(
      `${API_BASE_URL}/api/Product/UploadVideoUrlForProduct`,
      {
        headers: { Authorization: `Bearer ${accessToken}` },
        multipart: {
          file: { name: 'fake.mp4', mimeType: 'video/mp4', buffer: pngBytes },
        },
      }
    );
    expect(response.ok()).toBeFalsy();
    expect(response.status()).toBeGreaterThanOrEqual(400);
  });

  test('should reject videos above the configured 2 MB limit', async ({ request }) => {
    const response = await request.post(`${API_BASE_URL}/api/Product/UploadVideoUrlForProduct`, {
      headers: { Authorization: `Bearer ${accessToken}`, 'Accept-Language': 'en' },
      multipart: {
        file: { name: 'oversized.mp4', mimeType: 'video/mp4', buffer: Buffer.concat([mp4Fixture], 2_000_001) },
      },
    });

    // A refused file is a 422 validation_failed, its message under the multipart field's pointer.
    expect(response.status()).toBe(422);
    const body = await response.json();
    expect(body.errorCode).toBe('validation_failed');
    expect(body.fieldErrors['/file']).toEqual(['File size must not exceed 2 MB.']);
  });

  test('should accept a 32 MiB video within the configured 50 MiB limit', async ({ request }) => {
    // An MP4 free-space box increases the size without changing the video stream.
    const padding = Buffer.alloc(32 * 1024 * 1024 - mp4Fixture.length);
    padding.writeUInt32BE(padding.length);
    padding.write('free', 4, 'ascii');
    const video = Buffer.concat([mp4Fixture, padding]);

    const response = await request.post(`${API_BASE_URL}/api/Product/UploadLargeVideoUrlForProduct`, {
      headers: { Authorization: `Bearer ${accessToken}` },
      multipart: {
        file: { name: 'large.mp4', mimeType: 'video/mp4', buffer: video },
      },
    });

    expect(response.status()).toBe(200);
    expect((await response.json()).url).toMatch(/\.mp4$/);
  });

  test('should delete product via API', async ({ request }) => {
    const response = await request.delete(
      `${API_BASE_URL}/api/Product/DeleteProduct?id=${productId}`,
      { headers: { Authorization: `Bearer ${accessToken}` } }
    );
    expect(response.ok()).toBeTruthy();
  });

  test.afterAll(async ({ request }) => {
    await Promise.all(
      tableTestSeedIds.map((id) =>
        request.delete(
          `${API_BASE_URL}/api/Product/DeleteProduct?id=${id}`,
          { headers: { Authorization: `Bearer ${accessToken}` } }
        )
      )
    );
  });

  // Backend guarantee (PaginatedResultGenerator): a paginated query with no sort rules
  // must still be totally ordered — Id DESC (newest first) — so Skip/Take pages can
  // never repeat or drop rows. Asserted at the API level because row identity across
  // pages is invisible to the UI.
  test('paginated list without sort rules arrives Id-descending with disjoint pages', async ({ request }) => {
    const seedResponses = await Promise.all(
      Array.from({ length: 3 }, (_, i) =>
        request.put(`${API_BASE_URL}/api/Product/SaveProduct`, {
          headers: { Authorization: `Bearer ${accessToken}` },
          data: { productDTO: { ...TEST_PRODUCT_BODY.productDTO, name: `Default Order ${i}` } },
        })
      )
    );
    const seededIds: number[] = [];
    for (const res of seedResponses) {
      expect(res.ok()).toBeTruthy();
      seededIds.push((await res.json()).productDTO.id);
    }
    tableTestSeedIds.push(...seededIds);

    const fetchPage = async (first: number) => {
      const res = await request.post(`${API_BASE_URL}/api/Product/GetPaginatedProductList`, {
        headers: { Authorization: `Bearer ${accessToken}` },
        data: { filters: {}, first, rows: 2 },
      });
      expect(res.ok()).toBeTruthy();
      return (await res.json()) as { data: Array<{ id: number }>; totalRecords: number };
    };

    const page1 = await fetchPage(0);
    const page2 = await fetchPage(2);

    // Newest seeded product leads, ids strictly descend within and across pages.
    expect(page1.data[0].id).toBe(Math.max(...seededIds));
    const ids = [...page1.data, ...page2.data].map((p) => p.id);
    expect(ids).toEqual([...ids].sort((a, b) => b - a));
    expect(new Set(ids).size).toBe(ids.length);
  });

  // Relies on the product-list.component.ts override shipped in e2e-fixtures/frontend/app/
  // (spiderly-cli's default list declares only an Id filter, which can't exercise
  // text/numeric/boolean filters). Exercises the full stateful-table feature:
  // three filter kinds committed through the chip bar + multi-column sort + pagination,
  // then a page.reload() must restore every bit of state from sessionStorage — the
  // applied filters live under `${stateKey}:filters` (the store snapshot), while sort and
  // pagination stay in PrimeNG's own blob under `${stateKey}`.
  test('product list table restores filters, multi-sort, and pagination after refresh', async ({ page, request }) => {
    // 40 products so filters leave enough rows to span multiple pager pages:
    // 20 "Widget N" and 20 "Gadget N"; prices 10..410 step 10; stock 0..312 step 8;
    // all active so the boolean filter trivially matches.
    const seedResponses = await Promise.all(
      Array.from({ length: 40 }, (_, i) =>
        request.put(
          `${API_BASE_URL}/api/Product/SaveProduct`,
          {
            headers: { Authorization: `Bearer ${accessToken}` },
            data: {
              productDTO: {
                name: `${i % 2 === 0 ? 'Widget' : 'Gadget'} ${i}`,
                description: 'E2E table test seed',
                price: 10 + i * 10,
                stock: i * 8,
                isActive: true,
              },
            },
          }
        )
      )
    );
    for (const res of seedResponses) {
      expect(res.ok()).toBeTruthy();
      tableTestSeedIds.push((await res.json()).productDTO.id);
    }

    await authenticateBrowser(page, request);
    await page.goto('/product-list');
    await expect(page.locator('thead th').filter({ hasText: /^\s*Name\s*$/ }).first()).toBeVisible({ timeout: 15000 });

    const listPage = new BasePage(page);
    const stateKey = 'spiderly-table:/product-list';

    await listPage.applyTextFilter('Name', 'Widget');
    await listPage.applyNumericFilter('Price', 100, 'greaterThan');
    await listPage.applyBooleanFilter('IsActive', true);

    // Multi-sort: Price (asc→desc via tri-state), then Ctrl+click Stock for asc.
    await listPage.sortByColumn('Price');
    await listPage.sortByColumn('Price');
    await listPage.sortByColumn('Stock', { multi: true });

    // The table saves its state after a click, not inside it: the generated app coalesces
    // change detection (eventCoalescing: true), and the save runs in that later pass. So the
    // spec polls the stored state after each click. waitForLoadState('networkidle') does not
    // wait after a click, because networkidle fired at the last navigation; it waits only
    // after a reload (#458, 2026-11-18: CI read first 10 before the save, run 44182952878).
    type TableState = {
      multiSortMeta?: Array<{ field: string; order: number }>;
      first?: number;
    };
    await listPage.gotoTablePage(2);
    await expect.poll(async () => (await listPage.getSessionStorageEntry<TableState>(stateKey))?.first).toBeGreaterThan(0);

    const preReload = await listPage.getSessionStorageEntry<TableState>(stateKey);
    expect(preReload).not.toBeNull();
    expect(preReload!.multiSortMeta?.length).toBe(2);
    expect(preReload!.multiSortMeta?.some((m) => m.field === 'price' && m.order === -1)).toBeTruthy();
    expect(preReload!.multiSortMeta?.some((m) => m.field === 'stock' && m.order === 1)).toBeTruthy();

    // The store snapshot: filter id → { operator, value }, operators on the wire vocabulary.
    const preReloadFilters = await listPage.storedFilterSnapshot(stateKey);
    expect(preReloadFilters).not.toBeNull();
    expect(preReloadFilters!['name']).toEqual({ operator: 'contains', value: 'Widget' });
    expect(preReloadFilters!['price']).toEqual({ operator: 'greaterThan', value: 100 });
    expect(preReloadFilters!['isActive']).toEqual({ operator: 'equals', value: true });

    await page.reload();
    await page.locator('sidebar-menu').waitFor({ state: 'visible', timeout: 15000 });
    await page.waitForLoadState('networkidle');

    const postReload = await listPage.getSessionStorageEntry<typeof preReload>(stateKey);
    expect(postReload).toEqual(preReload);
    const postReloadFilters = await listPage.storedFilterSnapshot(stateKey);
    expect(postReloadFilters).toEqual(preReloadFilters);
    // The restored constraints are visible on the bar, one chip each.
    await expect(page.getByTestId('filter-chip')).toHaveCount(3);
    await expect(page.locator('.p-paginator-page-selected', { hasText: '2' })).toBeVisible();

    await listPage.clearTableFilters();
    // Clear reaches only the FILTERS (2026-09-06): the store empties and its requery effect
    // re-persists page one (the reset must survive a reload — see the "re-persists page one"
    // Karma pin), while the operator's sort stays exactly where it was, in the blob and on the
    // grid; the filter snapshot key goes because an empty snapshot is stored as absence.
    // The spec polls, for the reason given above the first poll.
    await expect.poll(async () => {
      const afterClear = await listPage.getSessionStorageEntry<TableState>(stateKey);
      return {
        first: afterClear?.first,
        keepsStockSort: afterClear?.multiSortMeta?.some((m) => m.field === 'stock' && m.order === 1) ?? false,
        filters: await listPage.storedFilterSnapshot(stateKey),
      };
    }).toEqual({ first: 0, keepsStockSort: true, filters: null });

    // The save exists so that a reload shows page one, no filters, and the sort kept.
    // The paginator shows page one before PrimeNG restores the stored state, so the spec
    // waits for the network to settle first, as after the first reload.
    await page.reload();
    await page.locator('sidebar-menu').waitFor({ state: 'visible', timeout: 15000 });
    await page.waitForLoadState('networkidle');
    await expect(page.locator('.p-paginator-page-selected', { hasText: /^\s*1\s*$/ })).toBeVisible();
    await expect(page.getByTestId('filter-chip')).toHaveCount(0);
    // A sorted header's name carries its multi-sort badge ("Price 1 Columns"), so match its start.
    await expect(page.getByRole('columnheader', { name: /^Price\b/ })).toHaveAttribute('aria-sort', 'descending');
    await expect(page.getByRole('columnheader', { name: /^Stock\b/ })).toHaveAttribute('aria-sort', 'ascending');
  });
});
