import { Injectable } from '@angular/core';
import { AbstractControl, FormArray, FormGroup } from '@angular/forms';
import { TranslocoService } from '@jsverse/transloco';
import {
  SpiderlyFormArray,
  SpiderlyFormControl,
  SpiderlyFormGroup,
} from '../components/spiderly-form-control/spiderly-form-control';
import { BaseEntity, SchemaAwareConstructor } from '../entities/base-entity';
import { FieldErrorsRefusal } from '../errors/field-errors-refusal';
import { SpiderlyError } from '../errors/spiderly-error';
import { capitalizeFirstChar, firstCharToUpper } from './helper-functions';
import { SpiderlyMessageService } from './spiderly-message.service';
import { ValidatorAbstractService } from './validator-abstract.service';

@Injectable({
  providedIn: 'root',
})
export class BaseFormService {
  constructor(
    private validatorService: ValidatorAbstractService,
    private messageService: SpiderlyMessageService,
    private translocoService: TranslocoService,
  ) {}

  initFormGroup = <T extends BaseEntity>(
    formGroup: SpiderlyFormGroup<T>,
    targetClass: SchemaAwareConstructor<T>,
    initialValues?: T,
    updateOnChangeControls?: (keyof T)[],
  ) => {
    if (!formGroup)
      throw new SpiderlyError('You need to instantiate the form group.');

    if (!targetClass) throw new SpiderlyError('You need to pass targetClass.');

    if (!initialValues) initialValues = {} as T;

    Object.keys(targetClass.schema).forEach((formControlName) => {
      const propSchema = targetClass.schema[formControlName];
      let propInitialValue = initialValues[formControlName];

      const existingControl = formGroup.get(formControlName);

      if (
        propSchema.type.endsWith('[]') &&
        propSchema.nestedConstructor &&
        propSchema.type !== 'Namebook[]'
      ) {
        if (existingControl instanceof SpiderlyFormArray) {
          this.initFormArray(
            existingControl,
            propSchema.nestedConstructor,
            propInitialValue,
          );
          this.validatorService.setFormArrayValidator(
            existingControl,
            targetClass.typeName,
          );
        } else {
          const control = new SpiderlyFormArray<T>(
            [],
            this.translocoService,
            this,
          );
          this.initFormArray(
            control,
            propSchema.nestedConstructor,
            propInitialValue,
          );

          control.label = formControlName;
          control.labelForDisplay = this.getTranslatedLabel(formControlName);
          this.validatorService.setFormArrayValidator(
            control,
            targetClass.typeName,
          );

          formGroup.setControl(formControlName, control);
        }
      } else if (
        propSchema.nestedConstructor &&
        propSchema.type !== 'Namebook[]'
      ) {
        if (existingControl instanceof SpiderlyFormGroup) {
          this.initFormGroup(
            existingControl,
            propSchema.nestedConstructor,
            propInitialValue,
          );
        } else {
          const control = new SpiderlyFormGroup({});
          this.initFormGroup(
            control,
            propSchema.nestedConstructor,
            propInitialValue,
          );
          formGroup.setControl(formControlName, control);
        }
      } else {
        const isArrayValued = propSchema.type.endsWith('[]');

        // HACK: Because on the backend id type is not nullable on generated DTOs, we need to do this, it's ugly hack and we should make it better.
        if (formControlName === 'id' && !propInitialValue) {
          propInitialValue = 0;
        }

        if (isArrayValued && propInitialValue == null) {
          propInitialValue = [];
        }

        if (existingControl instanceof SpiderlyFormControl) {
          existingControl.setValue(propInitialValue);
        } else {
          let control: SpiderlyFormControl;

          // Array-valued controls (multiselect/multiautocomplete selections) must
          // commit on change: their value mutates through overlay/chip interactions
          // that can end without the control ever having focus (PrimeNG's chip
          // remove stops propagation before the host focuses its hidden input), so
          // a blur-deferred commit leaves the deselect pending forever and the save
          // reads the OLD selection while the UI already shows the item removed.
          if (
            updateOnChangeControls?.includes(formControlName as keyof T) ||
            (formControlName.endsWith('Id') && formControlName.length > 2) ||
            propSchema.type === 'Date' ||
            isArrayValued
          ) {
            control = new SpiderlyFormControl(propInitialValue, {
              updateOn: 'change',
            });
          } else {
            control = new SpiderlyFormControl(propInitialValue, {
              updateOn: 'blur',
            });
          }

          control.label = formControlName;
          control.labelForDisplay = this.getTranslatedLabel(formControlName);
          control.parentClassName = targetClass.typeName;

          this.validatorService.setValidator(control, targetClass.typeName);

          formGroup.setControl(formControlName, control);
        }
      }
    });

    formGroup.targetClass = targetClass;

    return formGroup;
  };

  getTranslatedLabel(formControlName: string): string {
    if (formControlName.endsWith('Id') && formControlName.length > 2) {
      formControlName = formControlName.substring(
        0,
        formControlName.length - 2,
      );
    } else if (formControlName.endsWith('DisplayName')) {
      formControlName = formControlName.replace('DisplayName', '');
    }

    return this.translocoService.translate(firstCharToUpper(formControlName));
  }

  addNewFormGroupToFormArray<T extends BaseEntity>(
    formArray: SpiderlyFormArray<T>,
    targetClass: SchemaAwareConstructor<T>,
    initialValues: T,
    index: number,
  ): SpiderlyFormGroup {
    let helperFormGroup = new SpiderlyFormGroup({});
    this.initFormGroup(helperFormGroup, targetClass, initialValues);

    if (index == null) {
      formArray.push(helperFormGroup);
    } else {
      formArray.insert(index, helperFormGroup);
    }

    return helperFormGroup;
  }

  removeFormControlFromTheFormArray(
    formArray: SpiderlyFormArray,
    index: number,
  ) {
    if (index == null) throw new SpiderlyError('Can not pass null index.');

    formArray.removeAt(index);
  }

  initFormArray<T extends BaseEntity>(
    formArray: SpiderlyFormArray<T>,
    targetClass: SchemaAwareConstructor<T>,
    initialValues: T[] = [],
  ) {
    if (!formArray)
      throw new SpiderlyError(
        'You must pass a FormArray instance to be initialized or updated.',
      );

    if (!targetClass)
      throw new SpiderlyError('You did not initialize targetClass');

    formArray.formGroupInitialValues = {}; // When we need we can pass formGroupInitialValues to this method instead of assigning it to empty object
    formArray.targetClass = targetClass;

    initialValues.forEach((model, index) => {
      const existingControl = formArray.at(index);

      if (existingControl instanceof SpiderlyFormGroup) {
        this.initFormGroup(existingControl, targetClass, model);
      } else {
        let helperFormGroup: SpiderlyFormGroup = new SpiderlyFormGroup({});
        this.initFormGroup(helperFormGroup, targetClass, model);
        formArray.push(helperFormGroup);
      }
    });

    return formArray;
  }

  //#region Field errors from the server

  /**
   * Shows each field error of a refused save (a 422 `validation_failed`) under the control at its
   * JSON Pointer, with a red border, and scrolls to and focuses the first one on the page. Call it
   * from the save's error callback, with the error and the form group whose value was the request body.
   * An error stays until the person edits its control (its validators run again) or until
   * {@link clearFieldErrors}. An error whose control no Spiderly control component shows goes to the
   * toast with its own message, named by its control's label when the form holds that control.
   *
   * @returns the controls that now show an error.
   *
   * @example
   * ```ts
   * this.apiService.saveZoo(saveBody).subscribe({
   *   error: (error) => this.baseFormService.showFieldErrors(this.zooFormGroup, error),
   * });
   * ```
   */
  showFieldErrors = (
    formGroup: SpiderlyFormGroup,
    error: unknown,
  ): SpiderlyFormControl[] => {
    const refusal = FieldErrorsRefusal.of(error);
    if (refusal == null) return [];

    const shown: SpiderlyFormControl[] = [];

    refusal.pointers.forEach((pointer) => {
      const control = controlAt(formGroup, pointer);
      if (!(control instanceof SpiderlyFormControl)) return;

      if (control.hostOnScreen == null || control.disabled) {
        if (control.labelForDisplay)
          refusal.label(pointer, control.labelForDisplay);
        return;
      }

      control.setErrors({
        [FIELD_ERROR_KEY]: refusal.messagesAt(pointer).join(' '),
        [SERVER_ERROR_KEY]: true,
      });
      control.markAsDirty();
      refusal.claim(pointer);
      shown.push(control);
    });

    this.focusFirst(shown);

    return shown;
  };

  /**
   * Removes the server's field errors that {@link showFieldErrors} put on the controls of `formGroup`,
   * so a new save is checked again by the server. A control's own validators run again.
   */
  clearFieldErrors = (control: AbstractControl): void => {
    if (control instanceof FormGroup || control instanceof FormArray) {
      Object.values(control.controls).forEach((child: AbstractControl) =>
        this.clearFieldErrors(child),
      );
    } else if (control.errors?.[SERVER_ERROR_KEY]) {
      control.updateValueAndValidity();
    }
  };

  private focusFirst(controls: SpiderlyFormControl[]): void {
    const hosts = controls.map((control) => control.hostOnScreen);
    if (hosts.length === 0) return;

    const first = hosts.reduce((a, b) =>
      a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_PRECEDING ? b : a,
    );

    first.scrollIntoView({ block: 'center' });
    first.querySelector<HTMLElement>(FOCUSABLE)?.focus({ preventScroll: true });
  }

  //#endregion

  //#region Helpers

  showInvalidFieldsMessage = () => {
    this.messageService.warningMessage(
      this.translocoService.translate(
        'spiderly.YouHaveSomeInvalidFieldsDescription',
      ),
      this.translocoService.translate('spiderly.YouHaveSomeInvalidFieldsTitle'),
    );
  };

  generateNewNegativeId<T extends BaseEntity>(formArray: SpiderlyFormArray<T>) {
    return -formArray.getRawValue().filter((x) => x.id < 0).length - 1;
  }

  getSaveBodyMainDTOKey = (saveBodyClass: SchemaAwareConstructor<any>) => {
    const schema = saveBodyClass.schema;
    return Object.keys(schema).find(
      (k) => schema[k].isSaveBodyMainDTO === true,
    );
  };

  mapMainUIFormToSaveBody = <
    TMainUIForm extends BaseEntity,
    TSaveBody extends BaseEntity,
  >(
    mainUIFormClass: SchemaAwareConstructor<TMainUIForm>,
    mainUIFormValues: TMainUIForm,
  ): TSaveBody => {
    let saveBody = {} as TSaveBody;

    Object.keys(mainUIFormClass.schema).forEach((propName) => {
      const property = mainUIFormClass.schema[propName];
      const value = mainUIFormValues[propName];

      // Handle ordered one-to-many (e.g., "orderedItemsMainUIFormDTO" -> "orderedItemsSaveBodyDTO")
      if (
        propName.startsWith('ordered') &&
        propName.endsWith('MainUIFormDTO')
      ) {
        const newKey = propName.replace('MainUIFormDTO', 'SaveBodyDTO');
        // Recursively map nested DTOs
        const relatedEntity = property.nestedConstructor;
        saveBody[newKey] =
          value?.map((item) =>
            this.mapMainUIFormToSaveBody(relatedEntity, item),
          ) ?? [];
      }
      // Handle multi-select (e.g., "itemsIds" -> "selectedItemsIds")
      else if (propName.endsWith('Ids')) {
        saveBody[`selected${capitalizeFirstChar(propName)}`] = value ?? [];
      }
      // Handle multi-autocomplete (e.g., "itemsNamebookDTOList" -> "selectedItemsIds")
      else if (propName.endsWith('NamebookDTOList')) {
        saveBody[`selected${capitalizeFirstChar(propName)}`] = value ?? [];
      }
      // Handle the main DTO object (e.g., "entityDTO")
      else {
        saveBody[propName] = value;
      }
    });

    return saveBody;
  };

  isControlValid(
    control: SpiderlyFormControl | SpiderlyFormGroup | SpiderlyFormArray,
    controlNamesFromHtml?: string[],
  ): boolean {
    let invalid = false;

    if (control instanceof SpiderlyFormControl) {
      if (
        control.invalid &&
        (controlNamesFromHtml == null ||
          controlNamesFromHtml?.includes(control.label))
      ) {
        control.markAsDirty();
        invalid = true;
      }
    } else if (control instanceof SpiderlyFormGroup) {
      Object.keys(control.controls).forEach((key) => {
        const nestedControl = control.controls[key];
        if (!this.isControlValid(nestedControl, control.controlNamesFromHtml)) {
          invalid = true;
        }
      });
    } else if (control instanceof SpiderlyFormArray) {
      if (control.errors) {
        control.markAsDirty();
        this.messageService.warningMessage(control.errors['_']);
        invalid = true;
      }

      control.controls.forEach(
        (
          nestedControl:
            SpiderlyFormControl | SpiderlyFormGroup | SpiderlyFormArray,
        ) => {
          if (!this.isControlValid(nestedControl)) {
            invalid = true;
          }
        },
      );
    }

    if (invalid) {
      return false;
    }

    return true;
  }

  //#endregion
}

/** The error key that a control component shows under its field (`BaseControl.getValidationErrrorMessages`). */
const FIELD_ERROR_KEY = '_';
/** Marks an error that came from the server, so {@link BaseFormService.clearFieldErrors} knows it. */
const SERVER_ERROR_KEY = 'server';

const FOCUSABLE =
  'input:not([type="hidden"]):not([disabled]), textarea:not([disabled]), select:not([disabled]), [contenteditable="true"], [tabindex]:not([tabindex="-1"])';

/**
 * The control at a JSON Pointer (RFC 6901) into the value of `root`, or null when the form holds none:
 * `/zooDTO/name` is `root.controls.zooDTO.controls.name`, and `/animals/2/name` is item 2 of that list.
 */
const controlAt = (
  root: AbstractControl,
  pointer: string,
): AbstractControl | null => {
  if (!pointer.startsWith('/')) return null;

  let control: AbstractControl | null = root;
  for (const segment of pointer.substring(1).split('/')) {
    const name = segment.replace(/~1/g, '/').replace(/~0/g, '~');
    if (control instanceof FormArray)
      control = /^\d+$/.test(name) ? (control.at(Number(name)) ?? null) : null;
    else if (control instanceof FormGroup) control = control.get([name]);
    else return null;
    if (control == null) return null;
  }
  return control;
};
