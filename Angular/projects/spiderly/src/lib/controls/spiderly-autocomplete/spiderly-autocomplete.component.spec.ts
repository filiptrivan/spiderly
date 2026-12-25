import { Component, ViewChild } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormGroup } from '@angular/forms';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { AutoCompleteSelectEvent } from 'primeng/autocomplete';

import { SpiderlyFormControl } from '../../components/spiderly-form-control/spiderly-form-control';
import { ValidatorAbstractService } from '../../services/validator-abstract.service';
import { translocoTesting } from '../../testing/spec-support.spec';
import { SpiderlyTextboxComponent } from '../spiderly-textbox/spiderly-textbox.component';
import { SpiderlyAutocompleteComponent } from './spiderly-autocomplete.component';

// A details page for a person without the save permission calls form.disable().
// The autocomplete binds its own helper control, so it must copy the disabled state.
@Component({
  template: `
    <spiderly-textbox [control]="name" label="Name" />
    <spiderly-autocomplete [control]="product" label="Product" />
  `,
  imports: [SpiderlyTextboxComponent, SpiderlyAutocompleteComponent],
})
class HostComponent {
  name = new SpiderlyFormControl<string>(null);
  product = new SpiderlyFormControl<number>(null);
  form = new FormGroup({ name: this.name, product: this.product });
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
