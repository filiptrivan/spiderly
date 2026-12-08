import { CommonModule } from '@angular/common';
import {
  Component,
  computed,
  input,
  output,
  QueryList,
  signal,
  viewChild,
} from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { SortMeta } from 'primeng/api';
import { ButtonModule } from 'primeng/button';

import { SpiderlyFilterTemplateDirective } from '../directives/spiderly-filter-template.directive';
import { SpiderlyFilterAddMenuComponent } from './filter-add-menu.component';
import { SpiderlyFilterChipsComponent } from './filter-chips.component';
import { SpiderlyFilterEditorComponent } from './filter-editor.component';
import {
  FilterBarSource,
  FilterHandle,
  SortKeyLabel,
  SortPickOption,
} from './filter-store';
import { SpiderlySortMenuComponent } from './sort-menu.component';
import { provideSpiderlyScope } from '../i18n/spiderly-scope';

/**
 * The visible home of every applied constraint. This is what licenses a hidden column keeping its
 * filter: the header is no longer the only place a filter can be seen, so hiding a column stops
 * meaning "silently drop what it was filtering by".
 *
 * Everything drawn here comes from `applied()`, never from a draft — a chip over a half-typed
 * value would repeat the mistake the header's filter icon shipped, claiming the grid is narrowed
 * while it still shows every row.
 */
@Component({
  selector: 'spiderly-filter-bar',
  providers: [provideSpiderlyScope()],
  imports: [
    CommonModule,
    TranslocoDirective,
    ButtonModule,
    SpiderlyFilterAddMenuComponent,
    SpiderlyFilterChipsComponent,
    SpiderlyFilterEditorComponent,
    SpiderlySortMenuComponent,
  ],
  styleUrl: 'spiderly-filter-bar.component.scss',
  template: `
    <ng-container *transloco="let t">
      <!-- The e2e fixture drives this bar by its data-testid values: the filter helpers in
           tests/e2e-fixtures/frontend/tests/e2e/page-objects/base-page.ts (applyTextFilter,
           applyNumericFilter, applyBooleanFilter, clearTableFilters) and the storage asserts in
           specs/product-crud.spec.ts. A change to this DOM, the editor's commit flow or the
           persistence keys changes them in the same commit. A stale helper fails as a 30 s
           Playwright timeout on an element that no longer exists. -->
      <div class="filter-bar" data-testid="filter-bar">
        <spiderly-filter-chips
          [filters]="filters()"
          (edit)="startEditing($event)"
        ></spiderly-filter-chips>

        @if (sortOptions().length) {
          <!-- The chip is the PICKER's trigger (2026-09-06, grilled) — Polaris's always-present
               SortButton, in the slot the read-only chip held. Always rendered, sorted or not:
               with the trigger only on an active sort, an unsorted grid would have no way to
               sort by a hidden column, which is the capability the picker exists for. It
               replaced a read-only chip whose stated rationale ("an x would lie — the default
               snaps back") inverted the day a viewed table had no default: the operator was
               left with an inherited sort, no chip x, no clear button, and the one header that
               could un-sort it hidden. -->
          <button
            type="button"
            class="sort-chip"
            data-testid="sort-chip"
            [attr.aria-expanded]="sortMenu.isOpen()"
            (click)="sortMenu.toggle($event)"
          >
            <ng-container *ngTemplateOutlet="sortChipBody"></ng-container>
            <i class="pi pi-chevron-down sort-chip-caret" aria-hidden="true"></i>
          </button>
        } @else if (sort().length) {
          <!-- No options handed over — the chip stays what it was: one read-only place naming
               the ordering and which key is primary. -->
          <span class="sort-chip" data-testid="sort-chip">
            <ng-container *ngTemplateOutlet="sortChipBody"></ng-container>
          </span>
        }

        <!-- One home for the chip's sentence, whichever element renders it — the read-only
             branch never reaches the @else (it is gated on sort().length). -->
        <ng-template #sortChipBody>
          @if (sort().length) {
            <span class="sort-chip-label">{{ t('spiderly.SortedBy') }}</span>
            @for (key of sort(); track key.field; let last = $last) {
              <span class="sort-chip-key"
                >{{ key.label }} {{ key.descending ? '↓' : '↑' }}{{
                  last ? '' : ','
                }}</span
              >
            }
          } @else {
            <span class="sort-chip-label">{{ t('spiderly.Sort') }}</span>
          }
        </ng-template>

        @if (totalRecords() !== null) {
          <!-- What came back, next to the chips that say what was asked. An empty grid under a
               filter is otherwise a mystery. The CURRENT query's count only: the unfiltered total
               would cost a second request the paginator does not offer. -->
          <span class="filter-bar-count" data-testid="filter-bar-count">{{
            t('spiderly.ResultCount', { count: totalRecords() })
          }}</span>
        }

        @if (addable().length) {
          <!-- A popover, not an inline list. Seven filters already fill the toolbar row inline,
               and the orders grid declares nineteen — they would wrap into three lines and shove
               the table down the page. Shopify's Filters component opens its "more filters" the
               same way. The teleport into document.body costs the specs a container lookup; that
               cost belongs to the tests, not to the operator. -->
          <button
            pButton
            type="button"
            class="p-button-text p-button-sm filter-add"
            icon="pi pi-plus"
            [label]="t('spiderly.AddFilter')"
            data-testid="add-filter"
            [attr.aria-expanded]="addMenu.isOpen()"
            (click)="addMenu.toggle($event)"
          ></button>
        }

        @if (filters().applied().length) {
          <!-- The bar owns clearing now: the toolbar's button sat a row away from the chips it
               cleared, which is two affordances for one job. Emits rather than clearing the store
               itself, because whoever owns the query owns the requery and the persisted snapshot
               that follow a clear. Filters only — sort is its own channel (the picker above). -->
          <button
            pButton
            type="button"
            class="p-button-text p-button-sm filter-bar-clear"
            icon="pi pi-filter-slash"
            [label]="t('spiderly.ClearFilters')"
            data-testid="filter-bar-clear"
            (click)="clearAll.emit()"
          ></button>
        }

        <spiderly-sort-menu
          #sortMenu
          [sort]="sort()"
          [sortOptions]="sortOptions()"
          [sortIsDefault]="sortIsDefault()"
          (pick)="sortPick.emit($event)"
          (reset)="sortReset.emit()"
        ></spiderly-sort-menu>

        <spiderly-filter-add-menu
          #addMenu
          [addable]="addable()"
          (pick)="startEditing($event)"
        ></spiderly-filter-add-menu>

      </div>

      <!-- Its OWN ROW, directly under the chips. It used to render at the end of the bar, where
           the clear button's auto left margin pushed everything after it to the far right, so the
           control for the second filter opened across the screen from the click (Filip, on
           /tags). A popover anchored to the click was tried first and abandoned: PrimeNG's
           ng-content slot does not re-project content once the editor's @if has destroyed it, so
           reopening gave an empty container with overlayVisible true. A fixed row is predictable,
           which is the property the complaint was actually about.
           NO BACKTICKS IN THIS TEMPLATE: it is a JS template literal and one terminates it, with
           the error landing lines away. This is the second time. -->
      @if (editing(); as handle) {
        <spiderly-filter-editor
          [handle]="handle"
          [controlTemplates]="controlTemplates()"
          (applied)="editing.set(null)"
        ></spiderly-filter-editor>
      }
    </ng-container>
  `,
})
export class SpiderlyFilterBarComponent {
  readonly filters = input.required<FilterBarSource>();

  /** The current query's row count, supplied by whoever owns the query. Null hides the counter. */
  readonly totalRecords = input<number | null>(null);

  /**
   * What the grid is ordered by, in priority order and already LABELLED — the bar knows nothing
   * about columns, so whoever owns the sort resolves the names.
   */
  readonly sort = input<SortKeyLabel[]>([]);

  /**
   * What the picker offers, labelled by the owner — every sortable column, HIDDEN ones
   * included (their ordering is otherwise unreachable, which is the trap the picker closes).
   * Empty keeps the chip read-only and the picker off.
   */
  readonly sortOptions = input<SortPickOption[]>([]);

  /** Whether the grid already sits on its default ordering — gates the reset row, nothing else. */
  readonly sortIsDefault = input(true);

  /** Asked for, never done here — see the button's comment. */
  readonly clearAll = output<void>();

  /** A single-sort ask. Multi-sort stays a header gesture (ctrl-click); the picker replaces. */
  readonly sortPick = output<SortMeta>();

  /** Back to the owner's default ordering — the owner knows what that resolves to, not the bar. */
  readonly sortReset = output<void>();

  /**
   * Controls a consumer projected for specific filters, collected by whoever hosts this bar. A
   * filter with no template keeps the control the bar draws for its kind, so a table opts in one
   * filter at a time.
   */
  readonly controlTemplates = input<
    QueryList<SpiderlyFilterTemplateDirective> | undefined
  >(undefined);

  /** The filter whose control is open. One at a time: the bar edits, it is not a form. */
  readonly editing = signal<FilterHandle | null>(null);

  /**
   * What "+ Filter" offers: every declared filter that is not already on the bar. Sourced from the
   * DEFINITIONS, so a filter reaches this list whether or not it has a column, and whether or not
   * that column is visible. That is the whole reason the bar exists.
   *
   * `offered: false` filters stay out — they have a dedicated control of their own on the page
   * (a consuming app's order search box), so the generic entry point would give one question two homes.
   * Their chips still render: the applied list above reads no such flag.
   */
  readonly addable = computed(() => {
    const onBar = new Set(this.filters().applied().map((chip) => chip.id));

    return Object.entries(this.filters().definitions)
      .filter(([id, definition]) => !onBar.has(id) && definition.offered !== false)
      .map(([id, definition]) => ({ id, ...definition }));
  });

  private readonly addMenu = viewChild.required(SpiderlyFilterAddMenuComponent);

  /** Opens a filter's control. Where it renders, and why not a popover: the template comment. */
  startEditing(id: string): void {
    this.addMenu().isOpen.set(false);
    this.editing.set(this.filters().get(id));
  }
}
