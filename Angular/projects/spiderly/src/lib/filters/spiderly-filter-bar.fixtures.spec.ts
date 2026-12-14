import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { Popover } from 'primeng/popover';

import { translocoTesting } from '../testing/spec-support.spec';
import { FilterBarSource } from './filter-source';
import { SpiderlyFilterBarComponent } from './spiderly-filter-bar.component';

// The builders every spec of the filter bar renders it with: the bar, its two popovers, its
// editor row and the PrimeNG controls in that row.

// Typed, not `unknown`: the parameter IS the assertion that a store built from `createFilterStore`
// satisfies the bar's narrow source interface without the two agreeing on filter ids.
export function renderBar(filters: FilterBarSource): ComponentFixture<SpiderlyFilterBarComponent> {
  TestBed.configureTestingModule({
    imports: [
      SpiderlyFilterBarComponent,
      // Real words for the chip phrases, so the assertions read as the sentence an operator sees
      // rather than as a key. Through the helper's own `words` parameter, which this change added
      // for exactly this case — spreading the helper and then overwriting its `langs` left that
      // parameter dead for its motivating caller.
      TranslocoTestingModule.forRoot(
        translocoTesting({
          FilterChipContains: 'contains',
          FilterChipIn: 'is one of',
          FilterChipEquals: 'is',
          FilterChipBefore: 'before',
        }),
      ),
    ],
    providers: [provideNoopAnimations()],
  });

  const fixture = TestBed.createComponent(SpiderlyFilterBarComponent);
  fixture.componentRef.setInput('filters', filters);
  fixture.detectChanges();

  return fixture;
}

export const el = (fixture: { nativeElement: unknown }): HTMLElement =>
  fixture.nativeElement as HTMLElement;

// Pick a filter from "+ Filter" and open its control.
export type Rendered = { nativeElement: unknown; detectChanges(): void };

// Once open, PrimeNG appends the popover to document.body, where stale ones from earlier fixtures
// linger — so query THIS fixture's Popover instance, never the document. Same rule the column
// chooser's specs already follow (`overlayHolding()` in the data table spec).
// There is more than one popover on the bar now, so find the container by what it HOLDS rather
// than by position — an index would silently follow whichever was declared first.
export function overlay(fixture: Rendered, selector: string): HTMLElement {
  const containers = (fixture as unknown as ComponentFixture<unknown>).debugElement
    .queryAll(By.directive(Popover))
    .map((debugEl) => (debugEl.componentInstance as Popover).container)
    .filter(Boolean) as HTMLElement[];

  return containers.find((container) => container.querySelector(selector))!;
}

export function addMenu(fixture: Rendered): HTMLElement {
  return overlay(fixture, '[data-testid="add-filter-option"]');
}

// In-template, unlike the add menu: the editor is a row under the chips, not an overlay.
export function editor(fixture: Rendered): HTMLElement {
  return el(fixture).querySelector<HTMLElement>('[data-testid="filter-editor"]')!;
}

/**
 * The four PrimeNG controls render their own markup and open their lists in body-teleported
 * overlays, so these drive the control's OUTPUT — the same event a click produces, and the seam
 * this component actually consumes. Their internal DOM is PrimeNG's to change; what must not
 * change is what the control hands us and what the store does with it.
 */
export function control<T>(fixture: Rendered, type: new (...args: never[]) => T): T {
  return (fixture as unknown as ComponentFixture<unknown>).debugElement.query(
    By.directive(type as never),
  ).componentInstance as T;
}

export async function settle(fixture: Rendered): Promise<void> {
  fixture.detectChanges();
  await new Promise((resolve) => setTimeout(resolve, 50));
  await (fixture as unknown as ComponentFixture<unknown>).whenStable();
  fixture.detectChanges();
}

// Async because the popover renders its container a tick after toggle() — the same ritual
// openChooser follows in the data table's specs. One helper for both of the bar's popovers.
export async function openPopover(
  fixture: Rendered,
  triggerTestId: string,
  contentSelector: string,
): Promise<HTMLElement> {
  el(fixture)
    .querySelector<HTMLButtonElement>(`[data-testid="${triggerTestId}"]`)!
    .click();
  fixture.detectChanges();
  await (fixture as unknown as ComponentFixture<unknown>).whenStable();
  fixture.detectChanges();
  return overlay(fixture, contentSelector);
}

export async function openAddMenu(fixture: Rendered): Promise<void> {
  await openPopover(fixture, 'add-filter', '[data-testid="add-filter-option"]');
}

export async function startEditing(fixture: Rendered, index = 0): Promise<void> {
  await openAddMenu(fixture);

  Array.from(
    addMenu(fixture).querySelectorAll<HTMLButtonElement>(
      '[data-testid="add-filter-option"]',
    ),
  )[index].click();
  fixture.detectChanges();
  await (fixture as unknown as ComponentFixture<unknown>).whenStable();
  fixture.detectChanges();
}

export function typeAndApply(fixture: Rendered, value: string): void {
  const input = editor(fixture).querySelector<HTMLInputElement>(
    '[data-testid="filter-editor-value"]',
  )!;
  input.value = value;
  input.dispatchEvent(new Event('input'));
  fixture.detectChanges();

  editor(fixture)
    .querySelector<HTMLButtonElement>('[data-testid="filter-editor-apply"]')!
    .click();
  fixture.detectChanges();
}

export const chips = (fixture: { nativeElement: unknown }): HTMLElement[] =>
  Array.from(el(fixture).querySelectorAll('[data-testid="filter-chip"]'));
