import { Directive } from '@angular/core';

/**
 * Marks an `<ng-template>` projected into `spiderly-data-table` as the content between the
 * table's filter bar and its rows. A block element at the template's root takes the full width.
 * The table adds no wrapper and no spacing, so a template that renders nothing leaves no gap.
 *
 * The template binds to the consumer component. The table passes no context, as with
 * `SpiderlyDataTableActionsDirective`.
 *
 * @example
 * ```html
 * <spiderly-data-table [cols]="cols" [filters]="filters" [getPaginatedListObservableMethod]="...">
 *   <ng-template spiderlyDataTableBelowFilters>
 *     <p *ngIf="notice" style="margin: 8px 0 0">{{ notice }}</p>
 *   </ng-template>
 * </spiderly-data-table>
 * ```
 */
@Directive({
  selector: '[spiderlyDataTableBelowFilters]',
})
export class SpiderlyDataTableBelowFiltersDirective {}
