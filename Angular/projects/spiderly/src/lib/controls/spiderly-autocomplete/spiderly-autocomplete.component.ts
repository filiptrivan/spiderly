import { CommonModule } from '@angular/common';
import { Component, DestroyRef, inject, Input, OnInit } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule, ReactiveFormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  AutoCompleteCompleteEvent,
  AutoCompleteModule,
  AutoCompleteSelectEvent,
} from 'primeng/autocomplete';
import { InputGroupModule } from 'primeng/inputgroup';
import { InputGroupAddonModule } from 'primeng/inputgroupaddon';
import { RequiredComponent } from '../../components/required/required.component';
import { ValidatorAbstractService } from '../../services/validator-abstract.service';
import { BaseAutocompleteControl } from '../base-autocomplete-control';
import { SpiderlyFormControl } from '../../components/spiderly-form-control/spiderly-form-control';
import { Namebook } from '../../entities/namebook';

@Component({
  selector: 'spiderly-autocomplete',
  templateUrl: './spiderly-autocomplete.component.html',
  imports: [
    ReactiveFormsModule,
    FormsModule,
    AutoCompleteModule,
    InputGroupAddonModule,
    InputGroupModule,
    CommonModule,
    RequiredComponent,
    TranslocoDirective,
  ],
})
export class SpiderlyAutocompleteComponent
  extends BaseAutocompleteControl
  implements OnInit
{
  @Input() appendTo: any = 'body';
  /** Whether a clear button is shown. Defaults to `true`. */
  @Input() showClear: boolean = true;
  @Input() emptyMessage: string;
  @Input() displayName: string; // Added because when we initialize the object options are null
  helperFormControl = new SpiderlyFormControl<Namebook>(null, {
    updateOn: 'change',
  });

  private readonly destroyRef = inject(DestroyRef);

  constructor(
    protected override translocoService: TranslocoService,
    private validatorService: ValidatorAbstractService,
  ) {
    super(translocoService);
  }

  override ngOnInit() {
    super.ngOnInit();

    // The template binds helperFormControl, not control, so it copies control's disabled state:
    // a form.disable() (a person without the save permission) leaves no autocomplete editable.
    if (this.control.disabled) this.helperFormControl.disable({ emitEvent: false });
    this.control.statusChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((status) => {
        const disabled = status === 'DISABLED';
        if (disabled && this.helperFormControl.enabled)
          this.helperFormControl.disable({ emitEvent: false });
        else if (!disabled && this.helperFormControl.disabled)
          this.helperFormControl.enable({ emitEvent: false });
      });

    this.helperFormControl.label = this.control.label;
    this.validatorService.setValidator(
      this.helperFormControl,
      this.control.parentClassName,
    );

    if (this.control.value != null)
      this.helperFormControl.setValue({
        displayName: this.displayName,
        id: this.control.value,
      });

    if (this.emptyMessage == null) {
      this.emptyMessage = this.translocoService.translate('spiderly.EmptyMessage');
    }
  }

  search(event: AutoCompleteCompleteEvent) {
    this.onTextInput.next(event);
  }

  select(event: AutoCompleteSelectEvent) {
    const selectedOption: Namebook = event.value;
    this.control.setValue(selectedOption.id);
    this.helperFormControl.setValue({
      displayName: selectedOption.displayName,
      id: selectedOption.id,
    });
  }

  clear() {
    this.control.setValue(null);
    this.helperFormControl.setValue(null);
  }

  autocompleteMarkAsDirty() {
    this.dropdownMarkAsDirty();
    this.helperFormControl.markAsDirty();
  }
}
