// The contrast of a view tab's count, measured on the computed colours.

import { Component } from '@angular/core';
import { renderRows } from '../../testing/spec-support.spec';
import { SpiderlyDataTableComponent, TableView } from './spiderly-data-table.component';
import { cols, createFixture, emptyList, viewTabs } from './spiderly-data-table.fixtures.spec';

@Component({
  imports: [SpiderlyDataTableComponent],
  template: `
    <spiderly-data-table
      [cols]="cols"
      [views]="views"
      [getPaginatedListObservableMethod]="getList"
    ></spiderly-data-table>
  `,
})
class HostWithTwoCountedViewsComponent {
  cols = cols;
  views: TableView[] = [
    { id: 'all', label: 'Sve', count: 42 },
    { id: 'packing', label: 'Za pakovanje', count: 10 },
  ];
  getList = emptyList;
}

// The values of the Aura preset of @primeng/themes 19.1.3, which the specs do not load.
const AURA_TOKENS = {
  light: {
    '--p-text-muted-color': '#64748b',
    '--p-text-hover-muted-color': '#475569',
    '--p-content-border-color': '#e2e8f0',
    '--p-primary-color': '#10b981',
  },
  dark: {
    '--p-text-muted-color': '#a1a1aa',
    '--p-text-hover-muted-color': '#d4d4d8',
    '--p-content-border-color': '#3f3f46',
    '--p-primary-color': '#34d399',
  },
};

// WCAG 2 SC 1.4.3, Contrast (Minimum), for text of the count's size.
const AA_CONTRAST = 4.5;

// WCAG 2's relative luminance. It takes only an opaque colour, so a token that did not resolve
// (a transparent background) throws instead of being measured as black.
function luminance(color: string): number {
  const rgb = /^rgb\((\d+), (\d+), (\d+)\)$/.exec(color);
  if (!rgb) {
    throw new Error(`not an opaque rgb() colour: ${color}`);
  }
  const [r, g, b] = rgb.slice(1).map((channel) => {
    const c = Number(channel) / 255;
    return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

function contrastRatio(a: string, b: string): number {
  const [darker, lighter] = [luminance(a), luminance(b)].sort((x, y) => x - y);
  return (lighter + 0.05) / (darker + 0.05);
}

const countOf = (tab: HTMLElement): HTMLElement =>
  tab.querySelector<HTMLElement>('[data-testid="table-view-count"]')!;

describe('SpiderlyDataTableComponent — the contrast of a view tab\'s count', () => {
  for (const [theme, tokens] of Object.entries(AURA_TOKENS)) {
    it(`passes WCAG AA in an inactive tab and keeps the active tab's colour (Aura ${theme})`, async () => {
      const fixture = createFixture(HostWithTwoCountedViewsComponent);
      for (const [token, value] of Object.entries(tokens)) {
        (fixture.nativeElement as HTMLElement).style.setProperty(token, value);
      }
      await renderRows(fixture);
      const [active, inactive] = Array.from(viewTabs(fixture));
      expect(active.getAttribute('aria-selected')).toBe('true');
      expect(inactive.getAttribute('aria-selected')).toBe('false');

      const inactiveCount = getComputedStyle(countOf(inactive));
      expect(contrastRatio(inactiveCount.color, inactiveCount.backgroundColor))
        .withContext(`${inactiveCount.color} on ${inactiveCount.backgroundColor}`)
        .toBeGreaterThanOrEqual(AA_CONTRAST);

      expect(getComputedStyle(countOf(active)).color).toBe(getComputedStyle(active).color);
    });
  }
});
