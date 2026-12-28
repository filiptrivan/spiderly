import {
  FormArray,
  FormControl,
  FormControlOptions,
  FormGroup,
  ValidatorFn,
} from '@angular/forms';
import { TranslocoService } from '@jsverse/transloco';
import { MenuItem } from 'primeng/api';
import { Observable } from 'rxjs';
import { SchemaAwareConstructor } from '../../entities/base-entity';
import { Namebook } from '../../entities/namebook';
import { BaseFormService } from '../../services/base-form.service';
import { BaseEntity } from './../../entities/base-entity';
import type { BaseControl } from '../../controls/base-control';

export interface SpiderlyValidatorFn extends ValidatorFn {
  hasNotEmptyRule?: boolean;
}

// It's made like generic type because of <number>, <string> etc. not to put class like User.
export class SpiderlyFormControl<T = any> extends FormControl<T> {
  /**
   * Control name stored in label because it was easier than really accessing the FormControl's name
   */
  public label: string;
  /**
   * Translated label
   */
  public labelForDisplay: string;
  public required: boolean;
  public parentClassName: string;
  public type: string; // number, Date, string, Namebook[], number[]...
  private _spiderlyValidator: SpiderlyValidatorFn | null;
  private readonly hosts = new Set<BaseControl>();

  constructor(
    value: any,
    opts: FormControlOptions = null,
    required: boolean = false,
  ) {
    opts = opts ?? { updateOn: 'blur' };
    super(value, opts);
    this.required = required;
  }

  override getRawValue(): T {
    // Doing this because .value gets only not disabled values
    return super.getRawValue() as T;
  }

  /** @internal A Spiderly control component that renders this control registers itself. */
  attachHost(host: BaseControl): void {
    this.hosts.add(host);
  }

  /** @internal */
  detachHost(host: BaseControl): void {
    this.hosts.delete(host);
  }

  /**
   * The Spiderly control component that shows this control on the page, or null when none does.
   * A component in a hidden tab or a closed panel has no layout box, so it does not count.
   */
  get hostOnScreen(): BaseControl | null {
    for (const host of this.hosts) {
      if (host.element.getClientRects().length > 0) return host;
    }
    return null;
  }

  /**
   * @internal The server's message for the value it refused (`BaseFormService.showFieldErrors`).
   * It stays while the control holds that value, so a blur that writes the same value again keeps it.
   * It goes at the first change of the value, or at {@link clearFieldError}, which a component whose
   * control commits on blur calls at each edit.
   */
  showFieldError(message: string): void {
    this.fieldError = { message, refusedValue: this.value };
    // setErrors, not updateValueAndValidity: a shown error is no change of the value, so no valueChanges.
    this.setErrors(this.validator(this));
  }

  /** @internal Removes the server's message, and runs the control's own validators again. */
  clearFieldError(): void {
    if (this.fieldError == null) return;
    this.fieldError = null;
    // setErrors, as in showFieldError: a listener that writes the value back at each valueChanges
    // would undo the edit in progress. A disabled control has no errors until enable() runs its validators.
    if (this.enabled) this.setErrors(this.validator?.(this) ?? null);
  }

  private fieldError: { message: string; refusedValue: unknown } | null = null;

  // Angular runs `this.validator` at each updateValueAndValidity (AbstractControl._runValidator), so
  // the server's message is a validator too. Errors put with setErrors alone go at the next run.
  public override get validator(): SpiderlyValidatorFn | null {
    if (this.fieldError == null) return this._spiderlyValidator;

    return (control) => {
      const ownErrors = this._spiderlyValidator?.(control) ?? null;
      if (this.fieldError == null) return ownErrors;

      if (!sameValue(control.value, this.fieldError.refusedValue)) {
        this.fieldError = null;
        return ownErrors;
      }

      // '_' is the key that each control component shows (BaseControl.getValidationErrrorMessages).
      return { ...ownErrors, _: this.fieldError.message };
    };
  }

  public override set validator(validator: SpiderlyValidatorFn | null) {
    this._spiderlyValidator = validator;
    this.setValidators(validator);
  }
}

/** Whether two control values are the same: a number, a string, a Date, or a list of them or of Namebooks. */
const sameValue = (a: unknown, b: unknown): boolean =>
  Object.is(a, b) || JSON.stringify(a) === JSON.stringify(b);

type SpiderlyControlsOfType<TValue> = {
  [P in keyof TValue]: TValue[P] extends (infer U)[]
    ? U extends Namebook | string | number | Date | boolean
      ? SpiderlyFormControl<TValue[P]>
      : SpiderlyFormArray<U>
    : TValue[P] extends Date
      ? SpiderlyFormControl<TValue[P]>
      : TValue[P] extends object
        ? SpiderlyFormGroup<TValue[P]>
        : SpiderlyFormControl<TValue[P]>;
};

export class SpiderlyFormGroup<TValue = any> extends FormGroup {
  declare controls: SpiderlyControlsOfType<TValue>;

  constructor(controls: SpiderlyControlsOfType<TValue>) {
    super(controls);
  }

  override getRawValue(): TValue {
    // Doing this because .value gets only not disabled values
    return super.getRawValue() as TValue;
  }

  public targetClass: SchemaAwareConstructor<TValue>;
  public trackingId: string = crypto.randomUUID();
  public name?: string; // Using for nested form groups
  public saveObservableMethod?: (saveBody: any) => Observable<any>;
  public controlNamesFromHtml?: string[] = [];

  public getControl = <TKey extends Extract<keyof TValue, string>>(
    formControlName: TKey,
  ): SpiderlyControlsOfType<TValue>[TKey] => {
    if (
      this.controlNamesFromHtml.findIndex((x) => x === formControlName) === -1
    )
      this.controlNamesFromHtml.push(formControlName);

    let formControl = this.controls[formControlName];
    if (formControl == null) {
      console.error(
        `Spiderly: The property ${formControlName} in the form group ${this.targetClass.typeName} doesn't exist`,
      );
      return null;
    }

    return formControl;
  };
}

export class SpiderlyFormArray<
  TValue extends BaseEntity = any,
> extends FormArray {
  constructor(
    controls: SpiderlyControlsOfType<TValue>[],
    private translocoService: TranslocoService,
    private baseFormService: BaseFormService,
  ) {
    super(controls);
  }

  public label: string;
  public labelForDisplay: string;
  override value: TValue[]; // There is no getRawValue in FormArray
  public required: boolean;
  public formGroupInitialValues: Partial<TValue> = {};
  public targetClass: SchemaAwareConstructor<TValue>;
  public lastMenuIconIndexClicked: number;

  public getCrudMenuForOrderedData = () => {
    let crudMenuForOrderedData: MenuItem[] = [
      {
        label: this.translocoService.translate('spiderly.Remove'),
        icon: 'pi pi-minus',
        command: () => {
          this.baseFormService.removeFormControlFromTheFormArray(
            this,
            this.lastMenuIconIndexClicked,
          );
        },
      },
      {
        label: this.translocoService.translate('spiderly.AddAbove'),
        icon: 'pi pi-arrow-up',
        command: () => {
          this.baseFormService.addNewFormGroupToFormArray(
            this,
            this.targetClass,
            this.formGroupInitialValues,
            this.lastMenuIconIndexClicked,
          );
        },
      },
      {
        label: this.translocoService.translate('spiderly.AddBelow'),
        icon: 'pi pi-arrow-down',
        command: () => {
          this.baseFormService.addNewFormGroupToFormArray(
            this,
            this.targetClass,
            this.formGroupInitialValues,
            this.lastMenuIconIndexClicked + 1,
          );
        },
      },
    ];

    return crudMenuForOrderedData;
  };

  public addNewFormGroup = (index: number) => {
    this.baseFormService.addNewFormGroupToFormArray(
      this,
      this.targetClass,
      this.formGroupInitialValues,
      index,
    );
  };

  public getFormGroups = () => {
    return this.controls as SpiderlyFormGroup<TValue>[];
  };

  disableAllFormControls() {
    this.controls.forEach((segmentationItemFormGroup: SpiderlyFormGroup) => {
      Object.keys(segmentationItemFormGroup.controls).forEach((key) => {
        segmentationItemFormGroup.controls[key].disable();
      });
    });
  }

  enableAllFormControls() {
    this.controls.forEach((segmentationItemFormGroup: SpiderlyFormGroup) => {
      Object.keys(segmentationItemFormGroup.controls).forEach((key) => {
        segmentationItemFormGroup.controls[key].enable();
      });
    });
  }
}
