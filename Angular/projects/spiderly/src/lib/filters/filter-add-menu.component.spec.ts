
import { numberFilter, textFilter } from './filter-definitions';
import { createFilterStore } from './filter-store';
import {
  renderBar,
  addMenu,
  openAddMenu,
} from './spiderly-filter-bar.fixtures.spec';

// The add menu, opened from the bar that hosts it.
describe('SpiderlyFilterBarComponent', () => {
  // Nineteen filters is a list nobody scans. Typing has to reach them the way an operator would
  // actually type — lowercase and without diacritics, because "drzava" is what gets typed for
  // "Država" on any keyboard and the backend's own search is unaccented too.
  it('narrows the offered filters as you type, ignoring case and diacritics', async () => {
    const filters = createFilterStore({
      companyName: textFilter({ label: 'Firma' }),
      orderStatusId: numberFilter({ label: 'Status' }),
      shippingCountry: textFilter({ label: 'Država isporuke' }),
      handledBy: textFilter({ label: 'Đorđe' }),
    });

    const fixture = renderBar(filters);
    await openAddMenu(fixture);

    const search = addMenu(fixture).querySelector<HTMLInputElement>(
      '[data-testid="add-filter-search"]',
    )!;

    const offered = () =>
      Array.from(
        addMenu(fixture).querySelectorAll<HTMLElement>(
          '[data-testid="add-filter-option"]',
        ),
      ).map((option) => option.textContent!.trim());

    search.value = 'STA';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(offered()).toEqual(['Status']);

    search.value = 'drzava';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(offered()).toEqual(['Država isporuke']);

    // đ is the one that does NOT fall out of NFD — it is its own letter, not a d with a mark — so
    // it is mapped by hand, and it has to map the way the rest of the workspace maps it. Folding
    // it to "d" shipped first and made this exact search return nothing while the comment above
    // the function claimed it was the case being fixed.
    search.value = 'djordje';
    search.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    expect(offered()).toEqual(['Đorđe']);
  });

  // The menu is teleported into document.body with its popover, so its rules live at SCSS TOP
  // LEVEL, the list's and row's through _filter-menu.scss; a computed-style assert is what
  // notices if they move under :host and die silently (.claude/rules/library-scss.md).
  it('add menu styles survive the body teleport', async () => {
    const fixture = renderBar(
      createFilterStore({ companyName: textFilter({ label: 'Firma' }) }),
    );
    await openAddMenu(fixture);

    const menu = addMenu(fixture);
    const list = menu.querySelector('.filter-add-menu')!;
    const search = menu.querySelector('[data-testid="add-filter-search"]')!;
    const option = menu.querySelector('[data-testid="add-filter-option"]')!;

    expect(getComputedStyle(list).flexDirection).toBe('column');
    expect(getComputedStyle(search).position).toBe('sticky');
    expect(getComputedStyle(option).textAlign).toBe('left');
  });
});
