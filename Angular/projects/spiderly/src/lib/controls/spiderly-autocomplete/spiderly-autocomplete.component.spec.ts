import { Component, ViewChild } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormGroup } from '@angular/forms';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { AutoCompleteSelectEvent } from 'primeng/autocomplete';

import { SpiderlyFormControl } from '../../components/spiderly-form-control/spiderly-form-control';
import { ValidatorAbstractService } from '../../services/validator-abstract.service';
import { translocoTesting } from '../../testing/spec-support.spec';
import { SpiderlyAutocompleteComponent } from './spiderly-autocomplete.component';

// The autocomplete renders its helper control, not `control`: BaseControl.followDisabledState.
@Component({
  template: `<spiderly-autocomplete [control]="product" [disabled]="disabled" label="Product" />`,
  imports: [SpiderlyAutocompleteComponent],
})
class HostComponent {
  product = new SpiderlyFormControl<number>(null);
  form = new FormGroup({ product: this.product });
  disabled = false;
  @ViewChild(SpiderlyAutocompleteComponent) autocomplete: SpiderlyAutocompleteComponent;
}

describe('SpiderlyAutocompleteComponent disabled state', () => {
  let fixture: ComponentFixture<HostComponent>;
  let host: HostComponent;

  const autocompleteInput = (): HTMLInputElement =>
    fixture.nativeElement.querySelector('spiderly-autocomplete input');

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [HostComponent, TranslocoTestingModule.forRoot(translocoTesting())],
      providers: [
        provideNoopAnimations(),
        { provide: ValidatorAbstractService, useValue: { setValidator: () => {} } },
      ],
    });
    fixture = TestBed.createComponent(HostComponent);
    host = fixture.componentInstance;
  });

  it('is disabled when the form is disabled before the first render', () => {
    host.form.disable();
    fixture.detectChanges();

    expect(autocompleteInput().disabled).toBeTrue();
  });

  it('is disabled when the form is disabled after the first render', () => {
    fixture.detectChanges();
    host.form.disable();
    fixture.detectChanges();

    expect(autocompleteInput().disabled).toBeTrue();
  });

  it('is disabled by its [disabled] input', () => {
    host.disabled = true;
    fixture.detectChanges();

    expect(autocompleteInput().disabled).toBeTrue();
  });

  it('is enabled again and selects a value after form.enable()', () => {
    fixture.detectChanges();
    host.form.disable();
    fixture.detectChanges();
    host.form.enable();
    fixture.detectChanges();

    expect(autocompleteInput().disabled).toBeFalse();

    host.autocomplete.select({ value: { id: 1, displayName: 'x' } } as AutoCompleteSelectEvent);
    expect(host.product.value).toBe(1);
  });
});
