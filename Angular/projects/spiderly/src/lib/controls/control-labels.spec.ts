import { provideHttpClient } from '@angular/common/http';
import { Component, Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { provideMarkdown } from 'ngx-markdown';

import { SpiderlyFormControl } from '../components/spiderly-form-control/spiderly-form-control';
import { ValidatorAbstractService } from '../services/validator-abstract.service';
import { controlComponents, labelTextOf, translocoTesting } from '../testing/spec-support.spec';
import { SpiderlyCheckboxComponent } from './spiderly-checkbox/spiderly-checkbox.component';
import { SpiderlyEditorComponent } from './spiderly-editor/spiderly-editor.component';
import { SpiderlyFileComponent } from './spiderly-file/spiderly-file.component';
import { SpiderlyMultiAutocompleteComponent } from './spiderly-multiautocomplete/spiderly-multiautocomplete.component';
import { SpiderlyNumberComponent } from './spiderly-number/spiderly-number.component';
import { SpiderlyTextboxComponent } from './spiderly-textbox/spiderly-textbox.component';

// The library's own words for the editor's menus, by Quill's class of each menu. `shown` is the value
// that a menu draws as text in an empty editor.
const EDITOR_MENUS: Record<string, { key: string; word: string; shown?: string }> = {
  'ql-header': { key: 'EditorTextStyle', word: 'Text style', shown: 'Normal' },
  'ql-font': { key: 'EditorFont', word: 'Font', shown: 'Sans Serif' },
  'ql-color': { key: 'EditorTextColor', word: 'Text color' },
  'ql-background': { key: 'EditorBackgroundColor', word: 'Background color' },
  'ql-align': { key: 'EditorAlignment', word: 'Alignment' },
};
const editorWords = Object.fromEntries(
  Object.values(EDITOR_MENUS).map(({ key, word }) => [key, word]),
);

const FIELD = 'input, textarea, [role="combobox"]';

// spiderly-file has no field: its spec pins the names of its buttons.
const controls = controlComponents().filter(({ type }) => type !== SpiderlyFileComponent);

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

function render(component: Type<unknown>, inputs: Record<string, unknown> = {}): HTMLElement {
  const fixture = TestBed.createComponent(component);
  fixture.componentRef.setInput('control', controlOf('Field'));
  for (const [name, value] of Object.entries(inputs)) fixture.componentRef.setInput(name, value);
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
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

function menuButtonOf(editor: HTMLElement, quillClass: string): HTMLElement {
  return editor.querySelector<HTMLElement>(`.ql-picker.${quillClass} > [role="button"]`)!;
}

function chooseInMenu(editor: HTMLElement, quillClass: string, item: string) {
  menuButtonOf(editor, quillClass).dispatchEvent(new MouseEvent('mousedown'));
  editor
    .querySelector<HTMLElement>(`.ql-picker.${quillClass} .ql-picker-item[data-label="${item}"]`)!
    .click();
}

/** The menu's name, once the callbacks of the last change have run. */
async function menuNameOf(editor: HTMLElement, quillClass: string): Promise<string | null> {
  await new Promise((resolve) => setTimeout(resolve));
  return menuButtonOf(editor, quillClass).getAttribute('aria-label');
}

describe('Form controls: the label names the field', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [TranslocoTestingModule.forRoot(translocoTesting(editorWords))],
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

  for (const { type } of controls) {
    it(`${type.name}: its field has the label's text as its name`, async () => {
      const root = render(type);
      const field =
        type === SpiderlyEditorComponent ? await editableAreaOf(root) : root.querySelector(FIELD)!;

      expect(labelTextOf(field)).toBe('Field');
    });
  }

  it('spiderly-number with no label drawn gives its input the text', () => {
    const input = render(SpiderlyNumberComponent, { showLabel: false }).querySelector(FIELD)!;

    expect(input.getAttribute('aria-label')).toBe('Field');
  });

  it('spiderly-checkbox with an inline label gives its input the text', () => {
    const input = render(SpiderlyCheckboxComponent, { inlineLabel: true }).querySelector(FIELD)!;

    expect(input.getAttribute('aria-label')).toBe('Field');
  });

  it('spiderly-editor: its text area is a textbox of many lines, and each toolbar menu has a name', async () => {
    const root = render(SpiderlyEditorComponent);
    const area = await editableAreaOf(root);

    expect(area.getAttribute('role')).toBe('textbox');
    expect(area.getAttribute('aria-multiline')).toBe('true');
    const menus = Array.from(root.querySelectorAll('.ql-picker'));
    expect(menus.length).toBe(5);
    for (const [quillClass, { word, shown }] of Object.entries(EDITOR_MENUS)) {
      const name = shown ? `${word}: ${shown}` : word;
      expect(await menuNameOf(root, quillClass)).withContext(quillClass).toBe(name);
    }
  });

  it("spiderly-editor: the text style menu's name follows a choice in the menu", async () => {
    const root = render(SpiderlyEditorComponent);
    await editableAreaOf(root);

    chooseInMenu(root, 'ql-header', 'Heading');

    expect(await menuNameOf(root, 'ql-header')).toBe('Text style: Heading');
  });

  it("spiderly-editor: the text style menu's name follows the cursor to a line of another style", async () => {
    const control = controlOf('Field');
    control.setValue('<h2>Sub</h2><p>Body</p>');
    const fixture = TestBed.createComponent(SpiderlyEditorComponent);
    fixture.componentRef.setInput('control', control);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    await editableAreaOf(root);
    const quill = fixture.componentInstance.editor.getQuill();

    quill.setSelection(1);
    expect(await menuNameOf(root, 'ql-header')).toBe('Text style: Subheading');

    quill.setSelection('Sub\n'.length + 1);
    expect(await menuNameOf(root, 'ql-header')).toBe('Text style: Normal');
  });

  it('spiderly-editor: a menu that shows an icon keeps its bare name after a choice', async () => {
    const root = render(SpiderlyEditorComponent);
    await editableAreaOf(root);

    chooseInMenu(root, 'ql-align', 'center');

    expect(menuButtonOf(root, 'ql-align').getAttribute('data-label')).toBe('center');
    expect(await menuNameOf(root, 'ql-align')).toBe('Alignment');
  });

  it('spiderly-editor with no label text gives its text area no role, since a textbox needs a name', async () => {
    const area = await editableAreaOf(render(SpiderlyEditorComponent, { label: '' }));

    expect(area.hasAttribute('role')).toBeFalse();
    expect(area.hasAttribute('aria-labelledby')).toBeFalse();
  });

  it('spiderly-multiautocomplete: the label names its list, and no option holds its input', () => {
    const control = controlOf('Field');
    const fixture = TestBed.createComponent(SpiderlyMultiAutocompleteComponent);
    fixture.componentRef.setInput('control', control);
    const root = fixture.nativeElement as HTMLElement;
    const gift = { id: 1, displayName: 'Gift' };

    for (const value of [null, [gift], [gift, { id: 2, displayName: 'Second gift' }]]) {
      control.setValue(value);
      fixture.detectChanges();

      const context = `${value?.length ?? 0} chosen`;
      const list = root.querySelector('ul')!;
      expect(list.getAttribute('role')).withContext(context).toBe('group');
      expect(labelTextOf(list)).withContext(context).toBe('Field');
      expect(root.querySelector(FIELD)!.closest('[role="option"]')).withContext(context).toBeNull();
      const chosen = Array.from(list.querySelectorAll('li[aria-label]'));
      expect(chosen.length).withContext(context).toBe(value?.length ?? 0);
      for (const item of chosen) {
        expect(item.getAttribute('role')).withContext(context).toBe('group');
        // A group permits none of these.
        for (const name of ['aria-selected', 'aria-setsize', 'aria-posinset'])
          expect(item.hasAttribute(name)).withContext(`${context}: ${name}`).toBeFalse();
      }
    }
  });

  it('two controls with the same field name each keep their own name', () => {
    const fixture = TestBed.createComponent(TwoFormsComponent);
    fixture.detectChanges();
    const fields = (fixture.nativeElement as HTMLElement).querySelectorAll(FIELD);

    expect(Array.from(fields, labelTextOf)).toEqual(['First', 'Second']);
  });
});
