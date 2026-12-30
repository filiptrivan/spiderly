import { reflectComponentType, Type } from '@angular/core';
import { ComponentFixture } from '@angular/core/testing';
import { TranslocoTestingOptions } from '@jsverse/transloco';
import { Observable, of } from 'rxjs';
import { delay } from 'rxjs/operators';

import { PaginatedResult } from '../entities/paginated-result';

// Shared spec bootstrap. Named *.spec.ts so tsconfig.lib's `**/*.spec.ts`
// exclude keeps it out of the published library build while tsconfig.spec
// picks it up; it intentionally contains no tests.

// Every control in this library routes static text through Transloco (the
// `spiderly/no-untranslated-text` lint rule), so component specs boot it from this one empty-map
// config instead of each carrying its own copy.
export function translocoTesting(
  words: Record<string, string> = {},
): TranslocoTestingOptions {
  return {
    // Empty by default: a spec asserting on static text is usually asserting on the wrong thing.
    // `words` is for the cases where the RENDERED SENTENCE is the behaviour — a chip reading
    // "Firma sadrži Elektromont", or a count that must not be a bare digit — where matching the
    // key would pass while the sentence was nonsense. They are the library's own strings, so
    // they fill its `spiderly` scope, and preloading it keeps a library template rendering in the
    // change-detection pass that creates it, with no wait for the scope's inline loader.
    langs: { en: {}, 'spiderly/en': words },
    translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
    preloadLangs: true,
  };
}

// delay(0) so a result lands AFTER the change-detection pass that triggered the load, avoiding
// NG0100 from a synchronous lazy-load emission. It also buys the specs their most useful tool:
// a synchronously observable window in which the fetch is still in flight.
export const paginated = (
  data: any[],
  totalRecords: number = data.length,
): Observable<PaginatedResult> =>
  of({ data, totalRecords } as PaginatedResult).pipe(delay(0));

// The settle-and-render ritual. Anything driving a refetch must do it inside
// fixture.ngZone.run(...), or the delay(0) above is scheduled where whenStable will not wait
// for it and the assertion measures a still-pending table.
export async function renderRows(
  fixture: ComponentFixture<unknown>,
): Promise<HTMLElement> {
  await fixture.whenStable();
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

export const tbodyText = (fixture: ComponentFixture<unknown>): string =>
  (fixture.nativeElement as HTMLElement).querySelector('tbody')!.textContent!;

// One pin table for one shared declaration: `table-pending-veil()` in styles/layout/_mixins.scss,
// included by both list components. Written per-suite it had already drifted — the `color`
// line, which the mixin's own comment calls out as the fragile one, went unpinned in one copy.
// Colour and background resolve to the mixin's FALLBACKS here, since Karma loads no PrimeNG theme.
export function expectPendingVeil(mask: HTMLElement | null): void {
  expect(mask)
    .withContext('the overlay should be mounted while a fetch is pending')
    .toBeTruthy();

  const styles = getComputedStyle(mask!);
  // Chrome 158 reads the mixin's `flex-start` back as 'flow-start' (CI run 46539317622); Chrome 157
  // read 'flex-start'. Both are top-anchored.
  expect(['flex-start', 'flow-start'])
    .withContext('top-anchored, not centred over a table taller than the viewport')
    .toContain(styles.alignItems);
  expect(styles.paddingTop).withContext('padding-top').toBe('96px');
  expect(styles.backgroundColor)
    .withContext("PrimeNG's modal-strength scrim replaced")
    .not.toContain('0, 0, 0');
  expect(styles.color)
    .withContext('set with the background: SpinnerIcon paints fill="currentColor"')
    .toBe('rgb(51, 65, 85)');
}

/** The text of the elements that name `element`: its `aria-labelledby`, else its labels. */
export function labelTextOf(element: Element): string {
  const labelledBy = element.getAttribute('aria-labelledby');
  const labels = labelledBy
    ? [document.getElementById(labelledBy)]
    : Array.from((element as HTMLInputElement).labels ?? []);
  return labels.map((label) => label?.textContent?.trim()).join(' ');
}

// The Karma builder bundles the specs with webpack. Its parser turns require.context off, but not this.
declare global {
  interface ImportMeta {
    webpackContext(
      request: string,
      options: { recursive: boolean; regExp: RegExp },
    ): { keys(): string[]; (id: string): Record<string, unknown> };
  }
}

export interface ControlComponent {
  type: Type<unknown>;
  file: string;
}

/** Each component class exported by a `*.component.ts` file under controls/, with that file. */
export function controlComponents(): ControlComponent[] {
  const context = import.meta.webpackContext('../controls', { recursive: true, regExp: /\.component\.ts$/ });
  const controls = new Map<Type<unknown>, string>();
  for (const file of context.keys()) {
    for (const value of Object.values(context(file))) {
      if (typeof value === 'function' && reflectComponentType(value as Type<unknown>) !== null)
        controls.set(value as Type<unknown>, file);
    }
  }
  return [...controls].map(([type, file]) => ({ type, file }));
}
