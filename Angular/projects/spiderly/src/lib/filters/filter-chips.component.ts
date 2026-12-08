import { formatDate } from '@angular/common';
import { Component, inject, input, LOCALE_ID, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';

import { FilterOption } from './filter-definitions';
import { AppliedFilter, FilterBarSource } from './filter-source';
import { provideSpiderlyScope } from '../i18n/spiderly-scope';

/** One option's word for one value — the honest raw value when no option matches (failed lookup). */
function spellOptionValue(
  options: FilterOption[] | undefined,
  value: unknown,
): string {
  return String(options?.find((option) => option.value === value)?.label ?? value);
}

/**
 * One chip per applied filter, spelled as the sentence an operator reads: label, operator, value.
 * Its host is `display: contents`, so each chip is an item of the bar's own flex row.
 */
@Component({
  selector: 'spiderly-filter-chips',
  providers: [provideSpiderlyScope()],
  imports: [TranslocoDirective],
  styleUrl: 'filter-chips.component.scss',
  template: `
    <ng-container *transloco="let t">
      <!-- The e2e fixture drives these data-testid values: the comment at the top of the bar's
           template (spiderly-filter-bar.component.ts) names its files. -->
      @for (chip of filters().applied(); track chip.id) {
        <span class="filter-chip" data-testid="filter-chip">
          <!-- The chip body reopens the filter. Once applied it is no longer offered under
               "+ Filter", so without this the only way to narrow Elektromont to Elektro is to
               delete the filter and rebuild it. -->
          <button
            type="button"
            class="filter-chip-edit"
            data-testid="filter-chip-edit"
            (click)="edit.emit(chip.id)"
          >
            <!-- &ngsp; is a space the template parser keeps. Angular collapses whitespace
                 between elements by default, which glued these three into
                 "FirmacontainsElektromont" — how a screen reader reads the chip and how it
                 lands when copied, not merely how the spec saw it. The flex gap only spaced
                 them visually. -->
            <span class="filter-chip-label">{{ chip.label }}</span>&ngsp;
            <span class="filter-chip-operator">{{
              t(chip.operatorPhraseKey)
            }}</span>&ngsp;
            <span class="filter-chip-value">{{
              chip.kind === 'boolean'
                ? chip.value
                  ? t('spiderly.Yes')
                  : t('spiderly.No')
                : chipValue(chip)
            }}</span>
          </button>
          <button
            type="button"
            class="filter-chip-remove"
            data-testid="filter-chip-remove"
            [attr.aria-label]="t('spiderly.RemoveFilter')"
            (click)="filters().reset(chip.id)"
          >
            &times;
          </button>
        </span>
      }
    </ng-container>
  `,
})
export class SpiderlyFilterChipsComponent {
  readonly filters = input.required<FilterBarSource>();

  /** A chip body was clicked: whoever hosts the editor opens this filter's control. */
  readonly edit = output<string>();

  /** For the chip's date wording — the same locale mechanism the table's cells format with. */
  private readonly locale = inject(LOCALE_ID);

  /**
   * `In` is the multi-valued operator, so its chip reads as a list — in the OPTIONS' words, not
   * the wire's: "Status is one of 2, 3" narrates ids nobody chose by number. The lookup is live
   * off the definition rather than snapshotted at commit, because option lists can be filled
   * asynchronously (an admin/backend deploy race): a chip restored before the lookup answers
   * upgrades from ids to labels the moment the options land, and a failed lookup degrades to the
   * honest raw value.
   */
  chipValue(chip: AppliedFilter): string {
    // `String(date)` is the full JS toString — a GMT offset and a timezone name on a chip an
    // operator scans. Same formatDate + LOCALE_ID mechanism the table's cells use; mediumDate,
    // because shortDate's two-digit year reads badly on a chip claiming a boundary.
    if (chip.value instanceof Date) {
      return formatDate(chip.value, 'mediumDate', this.locale);
    }

    const options = this.filters().definitions[chip.id]?.options;

    return Array.isArray(chip.value)
      ? chip.value.map((value) => spellOptionValue(options, value)).join(', ')
      : spellOptionValue(options, chip.value);
  }
}
