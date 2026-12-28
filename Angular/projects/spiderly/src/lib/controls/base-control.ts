import { Component, DestroyRef, ElementRef, Input, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AbstractControl } from '@angular/forms';
import { TranslocoService } from '@jsverse/transloco';
import { SpiderlyFormControl } from '../components/spiderly-form-control/spiderly-form-control';

@Component({
  selector: 'base-control',
  template: '',
  styles: [],
  standalone: false,
})
export class BaseControl {
  private static instances = 0;
  private readonly instance = ++BaseControl.instances;
  /**
   * @internal The id of the element a person types in or ticks, for the label's `for`. It is unique to
   * the instance, since two forms on one page can hold the same field name.
   */
  readonly inputId = `spiderly-input-${this.instance}`;
  /** @internal The label's id, for a field that is no native input, which a `for` cannot name. */
  readonly labelId = `spiderly-label-${this.instance}`;

  // If you name it formControl: https://stackoverflow.com/a/54755671/21209982
  @Input() set control(control: SpiderlyFormControl<any>) {
    this._control?.detachHost(this);
    this._control = control;
    // A field error from the server goes to the control that a component shows (BaseFormService.showFieldErrors).
    this._control?.attachHost(this);
  }
  get control(): SpiderlyFormControl<any> {
    return this._control;
  }
  private _control: SpiderlyFormControl<any>;
  /** @internal The component's own element. */
  readonly element: HTMLElement = inject(ElementRef).nativeElement;
  @Input() disabled: boolean = false;
  /** Whether the field's label is rendered. Defaults to `true`. */
  @Input() showLabel: boolean = true;
  /** Whether the required (*) indicator is shown next to the label. Defaults to `true`. */
  @Input() showRequired: boolean = true;
  @Input() label: string = null; // NgModel/Want custom translation
  @Input() controlValid: boolean = true; // NgModel
  @Input() placeholder: string = '';
  /** Whether the info tooltip icon is shown next to the label. Defaults to `false`. */
  @Input() showTooltip: boolean = false;
  @Input() tooltipText: string = null;
  @Input() tooltipIcon: string = 'pi pi-info-circle';
  protected readonly destroyRef = inject(DestroyRef);
  constructor(protected translocoService: TranslocoService) {
    this.destroyRef.onDestroy(() => this._control?.detachHost(this));
  }

  /**
   * @internal Focuses the control's first focusable element, when its control holds the first error
   * of a refused save (BaseFormService.showFieldErrors). The page has already scrolled to it.
   */
  focusForFieldError(): void {
    this.element.querySelector<HTMLElement>(FOCUSABLE)?.focus({ preventScroll: true });
  }

  ngOnInit() {
    if (this.control != null && this.disabled == true) this.control.disable();
  }

  ngAfterViewInit() {}

  /**
   * A control whose template binds its own inner form control, not `control`, calls this in
   * `ngOnInit`. Then `form.disable()` and the `[disabled]` input disable the input it renders too.
   * It follows `control` until the component is destroyed.
   */
  protected followDisabledState(inner: AbstractControl): void {
    if (this.control.disabled) inner.disable({ emitEvent: false });
    this.control.statusChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((status) => {
        const disabled = status === 'DISABLED';
        if (disabled && inner.enabled) inner.disable({ emitEvent: false });
        else if (!disabled && inner.disabled) inner.enable({ emitEvent: false });
      });
  }

  /**
   * Every control's TEMPLATE renders without a control (`*ngIf="control"`, `control?.errors`,
   * spiderly-file's no-control custom uploads), and this was the one shared read that did not —
   * so an absent control took the whole page down through the label rather than rendering
   * label-less: an unhandled TypeError per change-detection pass, which the global ErrorHandler
   * turns into the generic error toast.
   *
   * That fixes the shared path only. `spiderly-autocomplete`, `spiderly-colorpicker` and
   * `spiderly-checkbox` (with `initializeToFalse`) still dereference `control` in their own
   * `ngOnInit`, so those three are not yet safe to hand an absent control.
   */
  getTranslatedLabel(): string {
    return this.label ?? this.control?.labelForDisplay;
  }

  /**
   * Whether the component shows its control's error: a client validator's error or a server's
   * (`BaseFormService.showFieldErrors`), once the control is dirty. The component then shows the
   * message under its input, and gives its PrimeNG input the `p-invalid` class (styles/shared.scss).
   */
  showsError(): boolean {
    return this.control?.errors != null && this.control.dirty;
  }

  getValidationErrrorMessages() {
    if (this.showsError()) {
      // It should always be one error message for single form control,
      // also i don't need to reassign it to null because it will be shown only when control.valid == false
      return this.control.errors['_'];
    }

    return null;
  }
}

const FOCUSABLE =
  'input:not([type="hidden"]):not([disabled]), textarea:not([disabled]), select:not([disabled]), [contenteditable="true"], [tabindex]:not([tabindex="-1"])';
