
import { MatchModeCodes } from '../enums/match-mode-enum-codes';
import { dateFilter, numberFilter, textFilter } from './filter-definitions';
import { createFilterStore } from './filter-store';
import {
  renderBar,
  startEditing,
  typeAndApply,
  chips,
} from './spiderly-filter-bar.fixtures.spec';

// The chips, rendered inside the bar that hosts them.
describe('SpiderlyFilterBarComponent', () => {
  it('draws one chip per applied filter and leaves uncommitted ones off it', async () => {
    const filters = createFilterStore({
      companyName: textFilter({ label: 'Firma' }),
      orderStatusId: numberFilter({ label: 'Status' }),
    });

    filters.set('companyName', {
      operator: MatchModeCodes.Contains,
      value: 'Elektromont',
    });
    filters.commit('companyName');

    // Set but never committed: the operator is still typing, so no chip.
    filters.set('orderStatusId', {
      operator: MatchModeCodes.In,
      value: [2, 3],
    });

    const fixture = renderBar(filters);

    expect(chips(fixture).length).toBe(1);
    expect(chips(fixture)[0].textContent).toContain('Firma');
    expect(chips(fixture)[0].textContent).toContain('Elektromont');
  });

  it("removes the filter when the chip's x is clicked", async () => {
    const filters = createFilterStore({
      companyName: textFilter({ label: 'Firma' }),
    });

    filters.set('companyName', {
      operator: MatchModeCodes.Contains,
      value: 'Elektromont',
    });
    filters.commit('companyName');

    const fixture = renderBar(filters);
    chips(fixture)[0]
      .querySelector<HTMLButtonElement>('[data-testid="filter-chip-remove"]')!
      .click();
    fixture.detectChanges();

    expect(filters.applied()).toEqual([]);
    expect(chips(fixture).length).toBe(0);
  });

  // "Firma Elektromont" leaves the operator to be guessed at, and a bar whose whole claim is that
  // it cannot lie must not omit the half that says HOW the grid is narrowed. Contains and
  // StartsWith return very different sets for the same typed value.
  // The chip is the visible claim about the grid, so a pick-list's chip must speak the OPTIONS'
  // language, not the wire's: "Status is one of 2, 3" narrates ids nobody chose by number. Read
  // LIVE from the definition rather than snapshotted at commit, because an app may fill option lists
  // asynchronously (the admin/backend deploy race) — a chip restored before the lookup answers
  // upgrades from ids to labels the moment the options land.
  it('spells a pick-list chip in option labels, falling back to the raw id when one is unknown', async () => {
    const filters = createFilterStore({
      orderStatusId: numberFilter({
        label: 'Status',
        options: [
          { value: 3, label: 'Processing' },
          { value: 8, label: 'Preparing' },
        ],
      }),
    });

    filters.set('orderStatusId', {
      operator: MatchModeCodes.In,
      value: [3, 8, 99],
    });
    filters.commit('orderStatusId');

    const fixture = renderBar(filters);

    expect(
      chips(fixture)[0].querySelector('.filter-chip-value')!.textContent!.trim(),
    ).toBe('Processing, Preparing, 99');
  });

  // `String(new Date())` is the full JS toString — "Sat Sep 05 2026 00:00:00 GMT+0200 (Central
  // European Summer Time)" on a chip an operator scans (Filip, on /orders). Dates go through the
  // same formatDate + LOCALE_ID mechanism the table's cells use; mediumDate, because shortDate's
  // two-digit year reads badly on a chip claiming a boundary. The harness runs Angular's default
  // en-US locale, so the assertion is that locale's medium date.
  it('spells a date chip in the locale’s words, never Date.toString', async () => {
    const filters = createFilterStore({
      createdAt: dateFilter({ label: 'Kreirano' }),
    });

    filters.setAndCommit('createdAt', {
      operator: MatchModeCodes.GreaterThan,
      value: new Date(2026, 8, 5),
    });

    const fixture = renderBar(filters);

    expect(
      chips(fixture)[0].querySelector('.filter-chip-value')!.textContent!.trim(),
    ).toBe('Sep 5, 2026');
  });

  it('spells the operator on the chip', async () => {
    const filters = createFilterStore({
      companyName: textFilter({ label: 'Firma' }),
    });

    const fixture = renderBar(filters);
    await startEditing(fixture);
    typeAndApply(fixture, 'Elektromont');

    expect(chips(fixture)[0].textContent!.replace(/\s+/g, ' ')).toContain(
      'Firma contains Elektromont',
    );
  });
});
