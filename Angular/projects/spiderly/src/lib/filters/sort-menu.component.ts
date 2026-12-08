import { Component, computed, input, output, signal, viewChild } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { SortMeta } from 'primeng/api';
import { Popover, PopoverModule } from 'primeng/popover';

import { SortKeyLabel, SortPickOption } from './sort-pick-option';
import { provideSpiderlyScope } from '../i18n/spiderly-scope';

/**
 * The sort picker's menu: every option the owner handed over, the active direction's arrow, and
 * a reset row while an override stands. Its trigger is the bar's sort chip, which calls `toggle`
 * and reads `isOpen`. Its host is `display: contents`, so its popover keeps its place in the
 * bar's flex row.
 */
@Component({
  selector: 'spiderly-sort-menu',
  providers: [provideSpiderlyScope()],
  imports: [TranslocoDirective, PopoverModule],
  styleUrl: 'sort-menu.component.scss',
  template: `
    <ng-container *transloco="let t">
      <!-- The e2e fixture drives these data-testid values: the comment at the top of the bar's
           template (spiderly-filter-bar.component.ts) names its files. -->
      <p-popover #sortMenu (onHide)="open.set(false)">
        <div class="filter-add-menu" role="menu">
          @for (option of sortRows(); track option.field) {
            <!-- Click sorts ascending; clicking the already-ascending option flips it. One
                 gesture, look, one gesture back — the header's cycle without needing the
                 header, so a hidden column's ordering is reachable too. -->
            <button
              type="button"
              role="menuitem"
              class="filter-add-option sort-menu-option"
              data-testid="sort-menu-option"
              (click)="pickSort(option); sortMenu.hide()"
            >
              <!-- &ngsp; keeps a real space between label and arrow — same collapse the
                   filter chip documents: without it the copied/read text is "Naziv↓". -->
              <span>{{ option.label }}</span>&ngsp;
              @if (option.arrow) {
                <span class="sort-menu-direction" aria-hidden="true">{{
                  option.arrow
                }}</span>
              }
            </button>
          }

          @if (!sortIsDefault()) {
            <!-- Only while there is an override to undo: at the default there is nothing to
                 reset, and a row that does nothing teaches people to stop reading the menu. -->
            <button
              type="button"
              role="menuitem"
              class="filter-add-option sort-menu-reset"
              data-testid="sort-menu-reset"
              (click)="reset.emit(); sortMenu.hide()"
            >
              {{ t('spiderly.ResetSort') }}
            </button>
          }
        </div>
      </p-popover>
    </ng-container>
  `,
})
export class SpiderlySortMenuComponent {
  /** What the grid is ordered by, in priority order — the source of each row's arrow. */
  readonly sort = input<SortKeyLabel[]>([]);

  /** The rows, labelled by the owner. */
  readonly sortOptions = input<SortPickOption[]>([]);

  /** Whether the grid already sits on its default ordering — gates the reset row, nothing else. */
  readonly sortIsDefault = input(true);

  /** A single-sort ask, its direction already decided here. */
  readonly pick = output<SortMeta>();

  /** Back to the owner's default ordering. */
  readonly reset = output<void>();

  protected readonly open = signal(false);

  /** For the trigger's aria-expanded. */
  readonly isOpen = this.open.asReadonly();

  private readonly popover = viewChild.required<Popover>('sortMenu');

  /** Opens or closes the menu at the trigger the event came from. */
  toggle(event: Event): void {
    this.popover().toggle(event);
    this.open.set(!this.open());
  }

  /**
   * The menu's rows: each option decorated with its ACTIVE direction's arrow (any key, not
   * just the primary), or null. A `computed`, not a per-row method call in the binding — the
   * popover's content is projected, so it change-detects even while closed, and a `find` per
   * option per pass is exactly what the filter editor's `operatorChoices` documents against.
   */
  readonly sortRows = computed(() => {
    const active = new Map(
      this.sort().map((key) => [key.field, key.descending] as const),
    );

    return this.sortOptions().map((option) => {
      const descending = active.get(option.field);
      return {
        ...option,
        arrow: descending == null ? null : descending ? '↓' : '↑',
      };
    });
  });

  /**
   * Ascending first; picking the already-ascending primary flips it. The direction is decided
   * HERE so the owner applies exactly what the menu showed — an owner guessing "toggle" from its
   * own state could disagree with a stale menu after a concurrent header click.
   */
  pickSort(option: SortPickOption): void {
    const primary = this.sort()[0];
    const order =
      primary?.field === option.field && !primary.descending ? -1 : 1;

    this.pick.emit({ field: option.field, order });
  }
}
