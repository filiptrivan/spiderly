import { Component, Input, OnInit, ViewChild } from '@angular/core';
import { BaseControl } from '../base-control';
import { ReactiveFormsModule, FormsModule } from '@angular/forms';
import { RequiredComponent } from '../../components/required/required.component';
import { CommonModule } from '@angular/common';
import { TranslocoService } from '@jsverse/transloco';
import { Editor, EditorModule, EditorInitEvent } from 'primeng/editor';
import { Observable } from 'rxjs';
import { UploadedFile, buildUploadFormData } from '../../entities/uploaded-file';

@Component({
  selector: 'spiderly-editor',
  templateUrl: './spiderly-editor.component.html',
  styles: [],
  imports: [
    CommonModule,
    ReactiveFormsModule,
    FormsModule,
    EditorModule,
    RequiredComponent,
  ],
})
export class SpiderlyEditorComponent extends BaseControl implements OnInit {
  @ViewChild(Editor) editor: Editor;

  @Input() uploadImageMethod: (formData: FormData) => Observable<UploadedFile>;
  /** The form's display name, sent as the upload's `name` so the image's address is readable. */
  @Input() name: string | null = null;
  /** Mirrors the entity property's [AcceptedFileTypes] so the picker matches what the server validates. */
  @Input() acceptedFileTypes: string[];

  constructor(protected override translocoService: TranslocoService) {
    super(translocoService);
  }

  override ngOnInit() {
    super.ngOnInit();
  }

  onEditorInit(event: EditorInitEvent) {
    const quill = event.editor;
    // A textbox needs a name, and ARIA permits no name on Quill's <div> without a role.
    if (this.getTranslatedLabel()) {
      quill.root.setAttribute('role', 'textbox');
      quill.root.setAttribute('aria-multiline', 'true');
      quill.root.setAttribute('aria-labelledby', this.labelId);
    }
    const toolbar = quill.getModule('toolbar');
    this.nameToolbarMenus(toolbar.container);

    if (this.uploadImageMethod) {
      toolbar.addHandler('image', () => this.imageHandler(quill));
    }
  }

  /** Quill draws each menu of the toolbar as a button with no name (Quill 2.0). */
  private nameToolbarMenus(toolbar: HTMLElement) {
    const buttonOf = (menu: string) => toolbar.querySelector(`.${menu} > .ql-picker-label`);

    const iconMenus: Record<string, string> = {
      'ql-color': this.translocoService.translate('spiderly.EditorTextColor'),
      'ql-background': this.translocoService.translate('spiderly.EditorBackgroundColor'),
      'ql-align': this.translocoService.translate('spiderly.EditorAlignment'),
    };
    for (const [menu, name] of Object.entries(iconMenus))
      buttonOf(menu)?.setAttribute('aria-label', name);

    const textMenus: Record<string, string> = {
      'ql-header': this.translocoService.translate('spiderly.EditorTextStyle'),
      'ql-font': this.translocoService.translate('spiderly.EditorFont'),
    };
    for (const [menu, name] of Object.entries(textMenus)) {
      const button = buttonOf(menu);
      if (button) this.nameWithVisibleValue(button, name);
    }
  }

  /**
   * An `aria-label` replaces the text that a menu shows, so the name holds that text too (WCAG 2.5.3).
   * Quill's CSS draws it from `data-label`, which Quill changes with no event of its own
   * (Quill 2.0.2).
   */
  private nameWithVisibleValue(button: Element, name: string) {
    const update = () => {
      const value = button.getAttribute('data-label');
      button.setAttribute('aria-label', value ? `${name}: ${value}` : name);
    };
    update();
    const observer = new MutationObserver(update);
    observer.observe(button, { attributeFilter: ['data-label'] });
    this.destroyRef.onDestroy(() => observer.disconnect());
  }

  private imageHandler(quill: any) {
    const input = document.createElement('input');
    input.setAttribute('type', 'file');
    input.setAttribute('accept', this.acceptedFileTypes?.join(',') ?? 'image/*');
    input.click();

    input.onchange = async () => {
      const file = input.files[0];
      if (file) {
        const formData = buildUploadFormData(file, this.name);

        this.uploadImageMethod(formData).subscribe((result: UploadedFile) => {
          const range = quill.getSelection(true);
          quill.insertEmbed(range.index, 'image', result.url);
          // Quill 2's built-in Image blot recognizes width/height as native attributes,
          // so formatText writes them directly onto the rendered <img>. Storefront uses
          // these to size the image up-front and prevent CLS. (0, 0) means the server
          // couldn't determine an intrinsic size (e.g. an SVG without width/viewBox) —
          // omit the attributes entirely rather than render an invisible 0×0 image.
          if (result.width && result.height) {
            quill.formatText(range.index, 1, { width: result.width, height: result.height });
          }
          quill.setSelection(range.index + 1);
        });
      }
    };
  }

  onClick() {
    let editableArea: HTMLElement =
      this.editor.el.nativeElement.querySelector('.ql-editor');

    editableArea.onblur = () => {
      this.control.markAsDirty();
    };
  }
}
