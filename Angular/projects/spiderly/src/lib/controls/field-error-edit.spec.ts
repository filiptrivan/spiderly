import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { provideMarkdown } from 'ngx-markdown';

import { SpiderlyFormControl } from '../components/spiderly-form-control/spiderly-form-control';
import { controlComponents, translocoTesting } from '../testing/spec-support.spec';
import { BaseControl } from './base-control';
import { SpiderlyAutocompleteComponent } from './spiderly-autocomplete/spiderly-autocomplete.component';
import { SpiderlyCalendarComponent } from './spiderly-calendar/spiderly-calendar.component';
import { SpiderlyCheckboxComponent } from './spiderly-checkbox/spiderly-checkbox.component';
import { SpiderlyColorPickerComponent } from './spiderly-colorpicker/spiderly-colorpicker.component';
import { SpiderlyDropdownComponent } from './spiderly-dropdown/spiderly-dropdown.component';
import { SpiderlyEditorComponent } from './spiderly-editor/spiderly-editor.component';
import { SpiderlyFileComponent } from './spiderly-file/spiderly-file.component';
import { SpiderlyMarkdownComponent } from './spiderly-markdown/spiderly-markdown.component';
import { SpiderlyMultiAutocompleteComponent } from './spiderly-multiautocomplete/spiderly-multiautocomplete.component';
import { SpiderlyMultiSelectComponent } from './spiderly-multiselect/spiderly-multiselect.component';
import { SpiderlyNumberComponent } from './spiderly-number/spiderly-number.component';
import { SpiderlyPasswordComponent } from './spiderly-password/spiderly-password.component';
import { SpiderlyTextareaComponent } from './spiderly-textarea/spiderly-textarea.component';
import { SpiderlyTextboxComponent } from './spiderly-textbox/spiderly-textbox.component';

type Field = HTMLInputElement | HTMLTextAreaElement;

const setText = (field: Field, text: string) => {
  field.value = text;
  field.dispatchEvent(new Event('input', { bubbles: true }));
};

// PrimeNG's number input reads `which`, and cancels the key, so the browser sends no `input` event.
const typeOneAtTheEnd = (field: Field) => {
  field.setSelectionRange(field.value.length, field.value.length);
  const key = new KeyboardEvent('keypress', { key: '1', bubbles: true, cancelable: true });
  Object.defineProperty(key, 'which', { value: 49 });
  field.dispatchEvent(key);
};

interface EditCase {
  type: Type<BaseControl>;
  refused: unknown;
  edit: (field: Field) => void;
  committed: unknown;
}

const CASES: EditCase[] = [
  { type: SpiderlyNumberComponent, refused: 120, edit: typeOneAtTheEnd, committed: 1201 },
  { type: SpiderlyTextboxComponent, refused: 'Lion', edit: (f) => setText(f, 'Lion1'), committed: 'Lion1' },
  { type: SpiderlyTextareaComponent, refused: 'Lion', edit: (f) => setText(f, 'Lion1'), committed: 'Lion1' },
  { type: SpiderlyPasswordComponent, refused: 'Lion', edit: (f) => setText(f, 'Lion1'), committed: 'Lion1' },
  { type: SpiderlyCheckboxComponent, refused: false, edit: (f) => f.click(), committed: true },
  { type: SpiderlyMarkdownComponent, refused: 'Lion', edit: (f) => setText(f, 'Lion1'), committed: 'Lion1' },
  { type: SpiderlyColorPickerComponent, refused: '#112233', edit: (f) => setText(f, '#112234'), committed: '#112234' },
];

// These commit the value at the edit itself, so the changed value removes the error.
const COMMIT_AT_THE_EDIT: Type<unknown>[] = [
  // BaseFormService.initFormGroup gives their values the 'change' mode.
  SpiderlyAutocompleteComponent,
  SpiderlyCalendarComponent,
  SpiderlyDropdownComponent,
  SpiderlyMultiAutocompleteComponent,
  SpiderlyMultiSelectComponent,
  // PrimeNG's editor marks the field touched right after each edit, which commits in 'blur' mode too.
  SpiderlyEditorComponent,
  // An upload and a remove set its value with setValue, which waits for no blur.
  SpiderlyFileComponent,
];

describe('The controls that this spec edits', () => {
  it('are all but those that commit at the edit itself', () => {
    const names = (types: Type<unknown>[]) => types.map((type) => type.name).sort();

    expect(names([...CASES.map(({ type }) => type), ...COMMIT_AT_THE_EDIT])).toEqual(
      names(controlComponents().map(({ type }) => type)),
    );
  });
});

// The value of a control in 'blur' mode changes only on blur, so each spec edits through the DOM, never with setValue.
describe("A server's field error in a control that commits on blur", () => {
  let fixture: ComponentFixture<BaseControl>;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [TranslocoTestingModule.forRoot(translocoTesting())],
      providers: [provideNoopAnimations(), provideMarkdown()],
    });
  });

  afterEach(() => {
    fixture.destroy();
    fixture.nativeElement.remove();
  });

  const showRefused = async (type: Type<BaseControl>, control: SpiderlyFormControl): Promise<Field> => {
    fixture = TestBed.createComponent(type);
    document.body.appendChild(fixture.nativeElement);
    fixture.componentInstance.control = control;
    fixture.detectChanges();
    await fixture.whenStable();

    const field = fixture.nativeElement.querySelector('input, textarea') as Field;
    field.focus();
    control.showFieldError('Refused.');
    control.markAsDirty();
    fixture.detectChanges();
    expect(errorText()).toBe('Refused.');
    expect(invalidLook()).not.toBeNull();
    return field;
  };

  const errorText = (): string | undefined =>
    fixture.nativeElement.querySelector('.spiderly-error-message')?.textContent.trim();
  const invalidLook = (): Element | null => fixture.nativeElement.querySelector('.p-invalid');

  const expectNoError = () => {
    expect(errorText()).toBeUndefined();
    expect(invalidLook()).toBeNull();
  };

  for (const { type, refused, edit, committed } of CASES) {
    it(`${type.name} removes it at the first edit, and commits the value on blur`, async () => {
      const control = new SpiderlyFormControl<any>(refused, { updateOn: 'blur' });
      const field = await showRefused(type, control);
      const emitted: unknown[] = [];
      control.valueChanges.subscribe((value) => emitted.push(value));
      const statuses: string[] = [];
      control.statusChanges.subscribe((status) => statuses.push(status));

      edit(field);
      fixture.detectChanges();

      expectNoError();
      expect(control.value).toEqual(refused);
      expect(emitted).toEqual([]);
      expect(statuses).toEqual(['VALID']);

      field.blur();
      fixture.detectChanges();

      expect(control.value).toEqual(committed);
    });

    it(`${type.name} keeps it through a focus and a blur with no edit`, async () => {
      const field = await showRefused(type, new SpiderlyFormControl<any>(refused, { updateOn: 'blur' }));

      field.blur();
      fixture.detectChanges();

      expect(errorText()).toBe('Refused.');
      expect(invalidLook()).not.toBeNull();
    });
  }

  it('SpiderlyNumberComponent removes it at a press of the plus button', async () => {
    await showRefused(SpiderlyNumberComponent, new SpiderlyFormControl(120, { updateOn: 'blur' }));

    const plus = fixture.nativeElement.querySelector('.p-inputnumber-increment-button') as HTMLElement;
    plus.dispatchEvent(new MouseEvent('mousedown', { bubbles: true }));
    plus.dispatchEvent(new MouseEvent('mouseup', { bubbles: true }));
    fixture.detectChanges();

    expectNoError();
  });

  // A cut and an undo change the text by the browser alone, so only the native `input` event tells of them.
  it('SpiderlyNumberComponent removes it at a cut', async () => {
    const field = await showRefused(SpiderlyNumberComponent, new SpiderlyFormControl(120, { updateOn: 'blur' }));

    setText(field, '12');
    fixture.detectChanges();

    expectNoError();
  });

  // PrimeNG draws the swatch's panel in the body, and a pick there gives no native `input` event.
  it('SpiderlyColorPickerComponent removes it at a pick in the swatch', async () => {
    await showRefused(SpiderlyColorPickerComponent, new SpiderlyFormControl('#112233', { updateOn: 'blur' }));

    (fixture.nativeElement.querySelector('.p-colorpicker-preview') as HTMLElement).click();
    fixture.detectChanges();
    const colors = document.querySelector('.p-colorpicker-color-selector') as HTMLElement;
    colors.dispatchEvent(new MouseEvent('mousedown', { bubbles: true }));
    document.dispatchEvent(new MouseEvent('mouseup', { bubbles: true }));
    fixture.detectChanges();

    expectNoError();
  });

  it("shows the control's own validator error for the value it holds, once the edit removes the server's", async () => {
    const name = new SpiderlyFormControl('Lion', { updateOn: 'blur' });
    name.validator = (control) => (control.value === 'Lion' ? { _: 'The name is too short.' } : null);
    const field = await showRefused(SpiderlyTextboxComponent, name);

    setText(field, 'Lion1');
    fixture.detectChanges();

    expect(errorText()).toBe('The name is too short.');
    expect(invalidLook()).not.toBeNull();
  });
});
