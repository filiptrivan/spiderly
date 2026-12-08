import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import {
  Component,
  computed,
  inject,
  input,
  output,
  QueryList,
  TemplateRef,
} from '@angular/core';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { ButtonModule } from 'primeng/button';
import { CheckboxModule } from 'primeng/checkbox';
import { DatePickerModule } from 'primeng/datepicker';
import { InputTextModule } from 'primeng/inputtext';
import { MultiSelectModule } from 'primeng/multiselect';
import { SelectModule } from 'primeng/select';

import { SpiderlyFilterTemplateDirective } from '../directives/spiderly-filter-template.directive';
import { MatchModeCodes } from '../enums/match-mode-enum-codes';
import { FilterValueKind } from './allowed-operators';
import { FilterHandle } from './filter-source';
import { provideSpiderlyScope } from '../i18n/spiderly-scope';

/**
 * The open filter's control: its operator, its value control for its kind (or the consumer's
 * projected one) and Apply. It edits the handle's draft; nothing reaches the bar or the query
 * until Apply commits it and emits `applied`.
 */
@Component({
  selector: 'spiderly-filter-editor',
  providers: [provideSpiderlyScope()],
  imports: [
    CommonModule,
    FormsModule,
    TranslocoDirective,
    ButtonModule,
    CheckboxModule,
    DatePickerModule,
    InputTextModule,
    MultiSelectModule,
    SelectModule,
  ],
  styleUrl: 'filter-editor.component.scss',
  template: `
    <ng-container *transloco="let t">
      <!-- The e2e fixture drives these data-testid values: the comment at the top of the bar's
           template (spiderly-filter-bar.component.ts) names its files. -->
      <div class="filter-editor" data-testid="filter-editor">
          <span class="filter-editor-label">{{ handle().label }}</span>

          @if (handle().operators.length > 1) {
            <p-select
              size="small"
              styleClass="filter-editor-operator"
              data-testid="filter-editor-operator"
              [options]="operatorChoices()"
              optionLabel="label"
              optionValue="value"
              [ngModel]="handle().operator() ?? handle().defaultOperator"
              (onChange)="pickOperator($event.value)"
            ></p-select>
          }

          @if (controlTemplate(); as projected) {
            <!-- The consumer's own control for this filter. Read the QueryList live rather than
                 indexing it into a Map: a QueryList already updates itself, and a template
                 declared inside a @for or an @if would go stale in a cached index. Same
                 reasoning as getCellTemplate. -->
            <ng-container
              *ngTemplateOutlet="projected; context: { $implicit: handle() }"
            ></ng-container>
          } @else if (handle().options) {
            <p-multiSelect
              size="small"
              styleClass="filter-editor-value"
              data-testid="filter-editor-value"
              [options]="handle().options"
              optionLabel="label"
              optionValue="value"
              [placeholder]="t('spiderly.All')"
              [ngModel]="handle().value()"
              (onChange)="draftValue($event.value)"
            ></p-multiSelect>
          } @else if (handle().kind === 'boolean') {
            <p-checkbox
              styleClass="filter-editor-value"
              data-testid="filter-editor-value"
              [binary]="true"
              [ngModel]="handle().value() === true"
              (onChange)="draftValue($event.checked)"
            ></p-checkbox>
          } @else if (handle().kind === 'date') {
            <p-datepicker
              size="small"
              styleClass="filter-editor-value"
              data-testid="filter-editor-value"
              [ngModel]="handle().value()"
              (ngModelChange)="draftValue($event)"
            ></p-datepicker>
          } @else if (handle().kind === 'text' || handle().kind === 'number') {
            <!-- A DOM control's raw value is always a string. It is coerced on the way into
                 the store (see coerce), which is the one place the value type can be got
                 right. Backticks are forbidden in this template: it is a JS template literal
                 and one terminates it, with the error landing lines away. -->
            <input
              pInputText
              pSize="small"
              [type]="handle().kind === 'number' ? 'number' : 'text'"
              class="filter-editor-value"
              data-testid="filter-editor-value"
              [value]="handle().value() ?? ''"
              (input)="draft($event)"
            />
          } @else {
            <!-- No control for this kind yet. A text box would write the wrong VALUE TYPE into
                 the store, which nothing checks at runtime — the operator is checked, the value
                 is not. Visibly missing beats silently wrong. -->
            <span data-testid="filter-editor-unsupported">{{
              t('spiderly.FilterControlNotAvailable')
            }}</span>
          }

        <button
          pButton
          type="button"
          class="p-button-sm filter-editor-apply"
          [label]="t('spiderly.Apply')"
          data-testid="filter-editor-apply"
          (click)="apply()"
        ></button>
      </div>
    </ng-container>
  `,
})
export class SpiderlyFilterEditorComponent {
  /** The filter whose control is open. */
  readonly handle = input.required<FilterHandle>();

  /**
   * Controls a consumer projected for specific filters. A filter with no template keeps the
   * control drawn here for its kind.
   */
  readonly controlTemplates = input<
    QueryList<SpiderlyFilterTemplateDirective> | undefined
  >(undefined);

  /** The draft was committed: whoever hosts the editor closes it. */
  readonly applied = output<void>();

  private readonly transloco = inject(TranslocoService);

  /** The raw-string controls only. Nothing reaches the bar or the query until `apply`. */
  draft(event: Event): void {
    this.draftValue(
      this.coerce(this.handle().kind, (event.target as HTMLInputElement).value),
    );
  }

  controlTemplate(): TemplateRef<unknown> | null {
    const match = this.controlTemplates()?.find(
      (candidate) => candidate.filterId === this.handle().id,
    );

    return match?.template ?? null;
  }

  /**
   * The open editor's operator options, already translated — p-select takes labels, not keys.
   *
   * A `computed`, not a method in the binding: both inputs are fixed for the life of an open
   * editor, and PrimeNG's `Select.options` setter deep-compares whatever it is handed — so a
   * freshly mapped array per change-detection pass paid for a recursive structural compare to
   * conclude nothing had changed.
   */
  readonly operatorChoices = computed(() =>
    this.handle().operators.map((option) => ({
      label: this.transloco.translate(option.labelKey),
      value: option.value,
    })),
  );

  /**
   * The ONE write path, whatever the control. Every PrimeNG control here hands back a value of
   * the right type already — a Date from the datepicker, a boolean from the checkbox, the whole
   * array from the multiselect — so only the raw string ones need coercing, and only they go
   * through `draft`.
   */
  draftValue(value: unknown): void {
    const handle = this.handle();
    handle.set({
      operator: handle.operator() ?? handle.defaultOperator,
      value,
    });
  }

  /**
   * Changing the direction re-commits nothing on its own — it rewrites the draft, so the operator
   * survives until Apply like the value does.
   */
  pickOperator(operator: MatchModeCodes): void {
    const handle = this.handle();
    handle.set({ operator, value: handle.value() });
  }

  /**
   * A DOM control hands back a string; the store holds the value type the filter declared.
   *
   * The empty case is the trap and it is not symmetric: `Number('')` is 0, so an emptied number
   * box would apply a filter for zero and draw a chip over a control the operator had just
   * cleared. `NaN` is folded in for the same reason — the store's `isBlank` cannot recognise
   * either of them as "nothing was entered", because by then they are perfectly good numbers.
   */
  private coerce(kind: FilterValueKind, raw: string): unknown {
    if (kind !== 'number') return raw;
    if (raw.trim() === '') return null;

    const parsed = Number(raw);

    return Number.isNaN(parsed) ? null : parsed;
  }

  apply(): void {
    this.handle().commit();
    this.applied.emit();
  }
}
