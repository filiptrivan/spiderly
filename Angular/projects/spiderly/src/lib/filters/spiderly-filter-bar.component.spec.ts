import { MatchModeCodes } from '../enums/match-mode-enum-codes';
import { numberFilter, textFilter } from './filter-definitions';
import { createFilterStore } from './filter-store';
import {
  renderBar,
  addMenu,
  editor,
  openAddMenu,
  startEditing,
  typeAndApply,
  chips,
} from './spiderly-filter-bar.fixtures.spec';

// The bar composes the chips, the add menu and the editor: these specs follow a filter across
// them. Each part's own behavior: the spec beside that part.

// The bar is the visible surface that lets a hidden column keep its filter. Everything it shows
// comes from `applied()`, so a chip can never claim a constraint the grid is not actually under.
describe('SpiderlyFilterBarComponent', () => {
  // "+ Filter" is what makes a filter reachable without a column, which is the whole point: the
  // firm a row prints on 82% of company orders has no column and no search, so the only way to
  // ask for it is a list that offers every DECLARED filter, not every visible one.
  it('offers the filters that are not applied, and not the ones that are', async () => {
    const filters = createFilterStore({
      companyName: textFilter({ label: 'Firma' }),
      orderStatusId: numberFilter({ label: 'Status' }),
    });

    filters.set('companyName', {
      operator: MatchModeCodes.Contains,
      value: 'Elektromont',
    });
    filters.commit('companyName');

    const fixture = renderBar(filters);
    await openAddMenu(fixture);

    const offered = Array.from(
      addMenu(fixture).querySelectorAll<HTMLElement>(
        '[data-testid="add-filter-option"]',
      ),
    ).map((option) => option.textContent!.trim());

    expect(offered).toEqual(['Status']);
  });

  // End to end through the DOM: pick a filter that has no column anywhere, type a value, apply,
  // and the grid is narrowed by it. This is the path `Order.CompanyName` had none of.
  it('applies a filter picked from the list, with the default operator for its kind', async () => {
    const filters = createFilterStore({
      companyName: textFilter({ label: 'Firma' }),
    });

    const fixture = renderBar(filters);
    await startEditing(fixture);

    const input = editor(fixture).querySelector<HTMLInputElement>(
      '[data-testid="filter-editor-value"]',
    )!;
    input.value = 'Elektromont';
    input.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    // Still a draft: nothing on the bar until Apply.
    expect(chips(fixture).length).toBe(0);

    editor(fixture)
      .querySelector<HTMLButtonElement>('[data-testid="filter-editor-apply"]')!
      .click();
    fixture.detectChanges();

    expect(filters.applied()).toEqual([
      {
        id: 'companyName',
        label: 'Firma',
        kind: 'text',
        // `Contains` is the text default: an operator nobody chose has to be the one a person
        // means by typing a fragment into a box.
        operator: MatchModeCodes.Contains,
        operatorPhraseKey: 'spiderly.FilterChipContains',
        value: 'Elektromont',
      },
    ]);
    expect(chips(fixture).length).toBe(1);
  });

  // An applied filter is a chip and no longer in "+ Filter", so without this the only way to
  // change Elektromont to Elektro is to remove the filter and build it again.
  it('reopens an applied filter from its chip, with its value in the control', async () => {
    const filters = createFilterStore({
      companyName: textFilter({ label: 'Firma' }),
    });

    const fixture = renderBar(filters);
    await startEditing(fixture);
    typeAndApply(fixture, 'Elektromont');

    expect(chips(fixture).length).toBe(1);

    chips(fixture)[0]
      .querySelector<HTMLButtonElement>('[data-testid="filter-chip-edit"]')!
      .click();
    fixture.detectChanges();

    expect(
      editor(fixture).querySelector<HTMLInputElement>(
        '[data-testid="filter-editor-value"]',
      )!.value,
    ).toBe('Elektromont');
  });

  // A filter can have a DEDICATED control somewhere on the page (a consuming app's order search box is a
  // placement of the store's mixedSearch filter). Offering it under "+ Filter" too gives one
  // question two entry points and confused the first operator who saw it — but the CHIP must
  // still render when it is applied, or the bar's claim to list every constraint breaks.
  it('does not offer a filter declared offered: false, yet still draws its chip', async () => {
    const filters = createFilterStore({
      mixedSearch: textFilter({ label: 'Pretraga', offered: false }),
      companyName: textFilter({ label: 'Firma' }),
    });

    const fixture = renderBar(filters);
    await openAddMenu(fixture);

    // UNAPPLIED, and still not offered — an applied filter leaves the menu anyway, which is how
    // a first version of this spec passed against a bar with no such feature.
    const offeredLabels = Array.from(
      addMenu(fixture).querySelectorAll('[data-testid="add-filter-option"]'),
    ).map((option) => option.textContent!.trim());
    expect(offeredLabels).toEqual(['Firma']);

    filters.setAndCommit('mixedSearch', {
      operator: MatchModeCodes.Contains,
      value: 'bosch',
    });
    fixture.detectChanges();

    expect(
      chips(fixture)[0].querySelector('.filter-chip-label')!.textContent!.trim(),
    ).toBe('Pretraga');
  });
});
