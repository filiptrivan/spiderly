import { provideHttpClient } from '@angular/common/http';
import { Component, Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { provideMarkdown } from 'ngx-markdown';

import { SpiderlyFormControl } from '../components/spiderly-form-control/spiderly-form-control';
import { ValidatorAbstractService } from '../services/validator-abstract.service';
import { translocoTesting } from '../testing/spec-support.spec';
import { BaseControl } from './base-control';
import { SpiderlyAutocompleteComponent } from './spiderly-autocomplete/spiderly-autocomplete.component';
import { SpiderlyCalendarComponent } from './spiderly-calendar/spiderly-calendar.component';
import { SpiderlyCheckboxComponent } from './spiderly-checkbox/spiderly-checkbox.component';
import { SpiderlyColorPickerComponent } from './spiderly-colorpicker/spiderly-colorpicker.component';
import { SpiderlyDropdownComponent } from './spiderly-dropdown/spiderly-dropdown.component';
import { SpiderlyEditorComponent } from './spiderly-editor/spiderly-editor.component';
import { SpiderlyMarkdownComponent } from './spiderly-markdown/spiderly-markdown.component';
import { SpiderlyMultiAutocompleteComponent } from './spiderly-multiautocomplete/spiderly-multiautocomplete.component';
import { SpiderlyMultiSelectComponent } from './spiderly-multiselect/spiderly-multiselect.component';
import { SpiderlyNumberComponent } from './spiderly-number/spiderly-number.component';
import { SpiderlyPasswordComponent } from './spiderly-password/spiderly-password.component';
import { SpiderlyTextareaComponent } from './spiderly-textarea/spiderly-textarea.component';
import { SpiderlyTextboxComponent } from './spiderly-textbox/spiderly-textbox.component';

const FIELD = 'input, textarea, [role="combobox"]';

const CONTROLS: Record<string, Type<BaseControl>> = {
  'spiderly-autocomplete': SpiderlyAutocompleteComponent,
  'spiderly-calendar': SpiderlyCalendarComponent,
  'spiderly-checkbox': SpiderlyCheckboxComponent,
  'spiderly-colorpicker': SpiderlyColorPickerComponent,
  'spiderly-dropdown': SpiderlyDropdownComponent,
  'spiderly-markdown': SpiderlyMarkdownComponent,
  'spiderly-multiautocomplete': SpiderlyMultiAutocompleteComponent,
  'spiderly-multiselect': SpiderlyMultiSelectComponent,
  'spiderly-number': SpiderlyNumberComponent,
  'spiderly-password': SpiderlyPasswordComponent,
  'spiderly-textarea': SpiderlyTextareaComponent,
  'spiderly-textbox': SpiderlyTextboxComponent,
};

function controlOf(labelForDisplay: string): SpiderlyFormControl<any> {
  const control = new SpiderlyFormControl<any>(null, { updateOn: 'change' });
  control.label = 'field';
  control.labelForDisplay = labelForDisplay;
  return control;
}

@Component({
  template: `
    <spiderly-textbox [control]="first" />
    <spiderly-textbox [control]="second" />
  `,
  imports: [SpiderlyTextboxComponent],
})
class TwoFormsComponent {
  first = controlOf('First');
  second = controlOf('Second');
}

function render(component: Type<BaseControl>, inputs: Record<string, unknown> = {}): HTMLElement {
  const fixture = TestBed.createComponent(component);
  fixture.componentRef.setInput('control', controlOf('Field'));
  for (const [name, value] of Object.entries(inputs)) fixture.componentRef.setInput(name, value);
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

/** The text of the elements that name `field`: its `aria-labelledby`, else its labels. */
function labelTextOf(field: Element): string {
  const labelledBy = field.getAttribute('aria-labelledby');
  const labels = labelledBy
    ? [document.getElementById(labelledBy)]
    : Array.from((field as HTMLInputElement).labels ?? []);
  return labels.map((label) => label?.textContent?.trim()).join(' ');
}

/** Quill's editable area. PrimeNG imports Quill once the editor renders, so it comes later. */
function editableAreaOf(editor: HTMLElement): Promise<Element> {
  return new Promise((resolve) => {
    const observer = new MutationObserver(() => {
      const area = editor.querySelector('.ql-editor[contenteditable]');
      if (!area) return;
      observer.disconnect();
      resolve(area);
    });
    observer.observe(editor, { childList: true, subtree: true, attributes: true });
  });
}

describe('Form controls: the label names the field', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [TranslocoTestingModule.forRoot(translocoTesting())],
      providers: [
        provideNoopAnimations(),
        provideHttpClient(),
        provideMarkdown(),
        {
          provide: ValidatorAbstractService,
          useValue: { setValidator: () => null, setFormArrayValidator: () => null },
        },
      ],
    });
  });

  for (const [name, component] of Object.entries(CONTROLS)) {
    it(`${name}: its field has the label's text as its name`, () => {
      expect(labelTextOf(render(component).querySelector(FIELD)!)).toBe('Field');
    });
  }

  it("spiderly-editor: its editable area has the label's text as its name", async () => {
    const area = await editableAreaOf(render(SpiderlyEditorComponent));

    expect(labelTextOf(area)).toBe('Field');
  });

  it('spiderly-number with no label drawn gives its input the text', () => {
    const input = render(SpiderlyNumberComponent, { showLabel: false }).querySelector(FIELD)!;

    expect(input.getAttribute('aria-label')).toBe('Field');
  });

  it('spiderly-checkbox with an inline label gives its input the text', () => {
    const input = render(SpiderlyCheckboxComponent, { inlineLabel: true }).querySelector(FIELD)!;

    expect(input.getAttribute('aria-label')).toBe('Field');
  });

  it('two controls with the same field name each keep their own name', () => {
    const fixture = TestBed.createComponent(TwoFormsComponent);
    fixture.detectChanges();
    const fields = (fixture.nativeElement as HTMLElement).querySelectorAll(FIELD);

    expect(Array.from(fields, labelTextOf)).toEqual(['First', 'Second']);
  });
});
