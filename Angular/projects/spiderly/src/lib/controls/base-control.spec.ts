import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { TranslocoTestingModule } from '@jsverse/transloco';

import { SpiderlyFormControl, SpiderlyFormGroup } from '../components/spiderly-form-control/spiderly-form-control';
import { BaseFormService } from '../services/base-form.service';
import { SpiderlyMessageService } from '../services/spiderly-message.service';
import { ValidatorAbstractService } from '../services/validator-abstract.service';
import { refusal, translocoTesting } from '../testing/spec-support.spec';
import { BaseControl } from './base-control';
import { SpiderlyCheckboxComponent } from './spiderly-checkbox/spiderly-checkbox.component';
import { SpiderlyNumberComponent } from './spiderly-number/spiderly-number.component';
import { SpiderlyPasswordComponent } from './spiderly-password/spiderly-password.component';
import { SpiderlyTextareaComponent } from './spiderly-textarea/spiderly-textarea.component';
import { SpiderlyTextboxComponent } from './spiderly-textbox/spiderly-textbox.component';

// getTranslatedLabel() is the shared read that used to throw, but each control below renders
// several other `control?.` bindings around it — so these are five templates' tolerance of an
// absent control, not five copies of one assertion. The three controls that dereference `control`
// in their own ngOnInit (autocomplete, colorpicker, checkbox with initializeToFalse) are excluded:
// they are not tolerant yet, see BaseControl.getTranslatedLabel.
const LABEL_BEARING_CONTROLS: Type<BaseControl>[] = [
  SpiderlyTextboxComponent,
  SpiderlyTextareaComponent,
  SpiderlyNumberComponent,
  SpiderlyPasswordComponent,
  SpiderlyCheckboxComponent,
];

describe('BaseControl with no control bound', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [TranslocoTestingModule.forRoot(translocoTesting())],
      providers: [provideNoopAnimations()],
    });
  });

  for (const type of LABEL_BEARING_CONTROLS) {
    it(`${type.name} renders with neither a control nor a label`, () => {
      const fixture = TestBed.createComponent(type);

      expect(() => fixture.detectChanges()).not.toThrow();
    });
  }

  it('prefers an explicit label over the control it does not have', () => {
    const fixture = TestBed.createComponent(SpiderlyTextboxComponent);
    fixture.componentInstance.label = 'Kod';
    fixture.detectChanges();

    expect(fixture.componentInstance.getTranslatedLabel()).toBe('Kod');
  });
});

// BaseFormService.showFieldErrors puts a server error only on a control that a component shows now.
describe('BaseControl and the control it shows', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [TranslocoTestingModule.forRoot(translocoTesting())],
      providers: [provideNoopAnimations()],
    });
  });

  it('shows the control it is given, and not the one before it, nor any after it is destroyed', () => {
    const before = new SpiderlyFormControl('Lion');
    const after = new SpiderlyFormControl('Tiger');
    const fixture = TestBed.createComponent(SpiderlyTextboxComponent);
    document.body.appendChild(fixture.nativeElement);

    fixture.componentInstance.control = before;
    fixture.detectChanges();
    expect(before.hostOnScreen).toBe(fixture.nativeElement);

    fixture.componentInstance.control = after;
    fixture.detectChanges();
    expect(before.hostOnScreen).toBeNull();
    expect(after.hostOnScreen).toBe(fixture.nativeElement);

    fixture.destroy();
    expect(after.hostOnScreen).toBeNull();
    fixture.nativeElement.remove();
  });
});

// A control that shows an error gives its PrimeNG input the class PrimeNG styles as invalid
// (`p-invalid`). Spiderly's shared styles draw it red, on focus too (styles/shared.scss).
describe('BaseControl, the invalid look of its input', () => {
  let formService: BaseFormService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [TranslocoTestingModule.forRoot(translocoTesting())],
      providers: [
        provideNoopAnimations(),
        { provide: SpiderlyMessageService, useValue: jasmine.createSpyObj('messages', ['errorMessage', 'warningMessage']) },
        { provide: ValidatorAbstractService, useValue: {} },
      ],
    });
    formService = TestBed.inject(BaseFormService);
  });

  // The PrimeNG element that carries the invalid look in each control's template.
  const CONTROLS: { type: Type<BaseControl>; input: string }[] = [
    { type: SpiderlyNumberComponent, input: 'p-inputnumber' },
    { type: SpiderlyTextboxComponent, input: 'input' },
  ];

  for (const { type, input } of CONTROLS) {
    const render = (control: SpiderlyFormControl) => {
      const fixture = TestBed.createComponent(type);
      document.body.appendChild(fixture.nativeElement);
      fixture.componentInstance.control = control;
      fixture.detectChanges();
      return { fixture, element: fixture.nativeElement.querySelector(input) as HTMLElement };
    };

    const remove = (fixture: { destroy(): void; nativeElement: HTMLElement }) => {
      fixture.destroy();
      fixture.nativeElement.remove();
    };

    it(`${type.name} marks its input invalid while it shows a server error, after a blur too`, () => {
      const capacity = new SpiderlyFormControl<any>(120);
      const { fixture, element } = render(capacity);

      formService.showFieldErrors(
        new SpiderlyFormGroup<any>({ capacity }),
        refusal({ '/capacity': ['The capacity is above the zoo size.'] }),
      );
      capacity.setValue(120); // A blur writes the same value again.
      fixture.detectChanges();

      expect(element.classList).toContain('p-invalid');
      expect(fixture.nativeElement.querySelector('.spiderly-error-message').textContent.trim()).toBe(
        'The capacity is above the zoo size.',
      );
      remove(fixture);
    });

    it(`${type.name} marks its input invalid for a client validator's error, once dirty`, () => {
      const capacity = new SpiderlyFormControl<any>(null);
      capacity.validator = (control) => (control.value == null ? { _: 'The capacity is required.' } : null);
      const { fixture, element } = render(capacity);

      expect(element.classList).not.toContain('p-invalid');

      capacity.markAsDirty();
      fixture.detectChanges();

      expect(element.classList).toContain('p-invalid');
      remove(fixture);
    });

    it(`${type.name} does not mark a valid dirty control invalid`, () => {
      const capacity = new SpiderlyFormControl<any>(120);
      const { fixture, element } = render(capacity);

      capacity.markAsDirty();
      fixture.detectChanges();

      expect(element.classList).not.toContain('p-invalid');
      remove(fixture);
    });
  }
});
