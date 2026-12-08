import { Component, computed, input, output, signal, viewChild } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { InputTextModule } from 'primeng/inputtext';
import { Popover, PopoverModule } from 'primeng/popover';

import { foldForSearch } from './fold-for-search';
import { provideSpiderlyScope } from '../i18n/spiderly-scope';

/** One row of the menu: the filter's id, and the label the row shows and the search matches. */
export interface AddableFilter {
  id: string;
  label: string;
}

/**
 * The "+ Filter" menu: the filters the bar hands over as `addable`, narrowed by a search box. Its
 * trigger is the bar's add button, which calls `toggle` and reads `isOpen`. Its host is
 * `display: contents`, so its popover keeps its place in the bar's flex row.
 */
@Component({
  selector: 'spiderly-filter-add-menu',
  providers: [provideSpiderlyScope()],
  imports: [TranslocoDirective, InputTextModule, PopoverModule],
  styleUrl: 'filter-add-menu.component.scss',
  template: `
    <ng-container *transloco="let t">
      <!-- The e2e fixture drives these data-testid values: the comment at the top of the bar's
           template (spiderly-filter-bar.component.ts) names its files. -->
      <p-popover #addMenu (onHide)="open.set(false); addSearch.set('')">
        <div class="filter-add-menu" role="menu">
          <input
            pInputText
            pSize="small"
            type="search"
            class="filter-add-search"
            data-testid="add-filter-search"
            [value]="addSearch()"
            [attr.aria-label]="t('spiderly.AddFilter')"
            [placeholder]="t('spiderly.Search')"
            (input)="addSearch.set($any($event.target).value)"
          />

          @for (option of offered(); track option.id) {
            <button
              type="button"
              role="menuitem"
              class="filter-add-option"
              data-testid="add-filter-option"
              (click)="choose(option.id); addMenu.hide()"
            >
              {{ option.label }}
            </button>
          }
        </div>
      </p-popover>
    </ng-container>
  `,
})
export class SpiderlyFilterAddMenuComponent {
  /** What "+ Filter" offers, decided by the bar: the bar also hides its button when it is empty. */
  readonly addable = input.required<readonly AddableFilter[]>();

  /** A filter was picked: whoever hosts the editor opens its control. */
  readonly pick = output<string>();

  protected readonly open = signal(false);

  /** For the trigger's aria-expanded. */
  readonly isOpen = this.open.asReadonly();

  /** Cleared when the popover closes, so reopening never starts inside someone's old query. */
  readonly addSearch = signal('');

  private readonly popover = viewChild.required<Popover>('addMenu');

  /** Opens or closes the menu at the trigger the event came from. */
  toggle(event: Event): void {
    this.popover().toggle(event);
    this.open.set(!this.open());
  }

  /** Marks the menu closed before the pick opens the editor, as its hide only lands later. */
  protected choose(id: string): void {
    this.open.set(false);
    this.pick.emit(id);
  }

  /**
   * `addable` narrowed by the search box. Matching is unaccented and case-folded because that is
   * how the label gets typed: "drzava" for "Država" on any keyboard without a Serbian layout. The
   * backend's own product search is unaccented for the same reason.
   */
  readonly offered = computed(() => {
    const needle = foldForSearch(this.addSearch());
    if (!needle) return this.addable();

    return this.addable().filter((option) =>
      foldForSearch(option.label).includes(needle),
    );
  });
}
