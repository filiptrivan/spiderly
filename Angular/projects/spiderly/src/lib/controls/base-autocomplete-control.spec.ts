import { HttpErrorResponse } from '@angular/common/http';
import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { AutoComplete } from 'primeng/autocomplete';

import {
  SpiderlyFormControl,
  SpiderlyFormGroup,
} from '../components/spiderly-form-control/spiderly-form-control';
import { Namebook } from '../entities/namebook';
import { FieldErrors } from '../errors/field-errors';
import { BaseFormService } from '../services/base-form.service';
import { SpiderlyMessageService } from '../services/spiderly-message.service';
import { ValidatorAbstractService } from '../services/validator-abstract.service';
import { translocoTesting } from '../testing/spec-support.spec';
import { SpiderlyAutocompleteComponent } from './spiderly-autocomplete/spiderly-autocomplete.component';
import { SpiderlyMultiAutocompleteComponent } from './spiderly-multiautocomplete/spiderly-multiautocomplete.component';

const REFUSAL = 'The zoo has no such animal.';

const ANIMALS: Namebook[] = [
  { id: 1, displayName: 'Lion' },
  { id: 2, displayName: 'Tiger' },
];

// Each control loads its options when it asks for them, as a page does from its API.
@Component({
  template: `
    <spiderly-autocomplete
      [control]="formGroup.controls.favouriteAnimalId"
      [options]="favouriteAnimalOptions"
      (onTextInput)="favouriteAnimalOptions = animals"
    />
    <spiderly-multiautocomplete
      [control]="formGroup.controls.animalIds"
      [options]="animalOptions"
      (onTextInput)="animalOptions = animals"
    />
  `,
  imports: [SpiderlyAutocompleteComponent, SpiderlyMultiAutocompleteComponent],
})
class ZooFormComponent {
  animals = ANIMALS;
  favouriteAnimalOptions: Namebook[] = [];
  animalOptions: Namebook[] = [];
  formGroup = new SpiderlyFormGroup<{ favouriteAnimalId: number; animalIds: Namebook[] }>({
    favouriteAnimalId: new SpiderlyFormControl<number>(null),
    animalIds: new SpiderlyFormControl<Namebook[]>([]),
  });
}

describe('BaseAutocompleteControl, the focus that opens its list of options', () => {
  let fixture: ComponentFixture<ZooFormComponent>;
  let form: ZooFormComponent;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [ZooFormComponent, TranslocoTestingModule.forRoot(translocoTesting())],
      providers: [
        provideNoopAnimations(),
        { provide: SpiderlyMessageService, useValue: jasmine.createSpyObj('messageService', ['errorMessage']) },
        { provide: ValidatorAbstractService, useValue: { setValidator: () => null } },
      ],
    });
    fixture = TestBed.createComponent(ZooFormComponent);
    form = fixture.componentInstance;
    document.body.appendChild(fixture.nativeElement);
    fixture.detectChanges();
  });

  afterEach(() => {
    (document.activeElement as HTMLElement | null)?.blur();
    fixture.destroy();
    fixture.nativeElement.remove();
  });

  const refuse = (pointer: string) => {
    const error = new HttpErrorResponse({ status: 422 });
    FieldErrors.attach(error, new FieldErrors({ [pointer]: [REFUSAL] }));
    TestBed.inject(BaseFormService).showFieldErrors(form.formGroup, error);
    fixture.detectChanges();
  };

  // The PrimeNG autocomplete inside the Spiderly control whose tag is `selector`.
  const autoCompleteIn = (selector: string): AutoComplete =>
    fixture.debugElement.query(By.css(selector)).query(By.directive(AutoComplete)).componentInstance;

  const inputIn = (selector: string): HTMLInputElement => autoCompleteIn(selector).inputEL.nativeElement;

  const listIsOpen = (selector: string): boolean => autoCompleteIn(selector).overlayVisible === true;

  const cases: { selector: string; pointer: string }[] = [
    { selector: 'spiderly-autocomplete', pointer: '/favouriteAnimalId' },
    { selector: 'spiderly-multiautocomplete', pointer: '/animalIds' },
  ];

  for (const { selector, pointer } of cases) {
    it(`keeps the ${selector}'s list closed when showFieldErrors focuses it, so the list does not cover the error`, () => {
      refuse(pointer);

      expect(document.activeElement).toBe(inputIn(selector));
      expect(listIsOpen(selector)).toBeFalse();
      expect(fixture.nativeElement.querySelector(`${selector} .spiderly-error-message`)?.textContent?.trim()).toBe(REFUSAL);
    });

    it(`opens the ${selector}'s list when the person focuses it`, () => {
      inputIn(selector).focus();
      fixture.detectChanges();

      expect(listIsOpen(selector)).toBeTrue();
    });

    it(`opens the ${selector}'s list when the person focuses it again after showFieldErrors focused it`, () => {
      refuse(pointer);
      inputIn(selector).blur();
      inputIn(selector).focus();
      fixture.detectChanges();

      expect(listIsOpen(selector)).toBeTrue();
    });
  }
});
