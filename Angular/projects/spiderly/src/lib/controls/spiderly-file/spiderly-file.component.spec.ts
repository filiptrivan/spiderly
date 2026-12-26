import { provideHttpClient } from '@angular/common/http';
import { Component, Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { FileUpload } from 'primeng/fileupload';

import { SpiderlyMessageService } from '../../services/spiderly-message.service';
import { ValidatorAbstractService } from '../../services/validator-abstract.service';
import { translocoTesting } from '../../testing/spec-support.spec';
import { SpiderlyFormControl } from '../../components/spiderly-form-control/spiderly-form-control';
import {
  SpiderlyFileComponent,
  SpiderlyFileSelectEvent,
} from './spiderly-file.component';

@Component({
  template: `<spiderly-file
    label="Document"
    [acceptedFileTypes]="['application/pdf']"
    [maxFileSize]="1000"
    [multiple]="multiple"
    (onFileSelected)="selected.push($event)"
  />`,
  imports: [SpiderlyFileComponent],
})
class HostComponent {
  multiple = false;
  selected: SpiderlyFileSelectEvent[] = [];
}

// Drives PrimeNG's own onFileSelect, so its validate() decides what currentFiles holds.
function pick(fixture: ComponentFixture<unknown>, ...files: File[]): void {
  fixture.debugElement
    .query(By.directive(FileUpload))
    .injector.get(FileUpload)
    .onFileSelect({ type: 'change', target: { files } });
}

// An image is emitted only after the browser has tried to load it, so the event comes later.
async function waitForSelected(selected: SpiderlyFileSelectEvent[]): Promise<void> {
  for (let i = 0; i < 100 && selected.length === 0; i++)
    await new Promise((resolve) => setTimeout(resolve, 10));
}

const bytesOf = (base64: string): Uint8Array =>
  Uint8Array.from(atob(base64), (c) => c.charCodeAt(0));

const pdf = (name: string, size: number): File =>
  new File([new Uint8Array(size)], name, { type: 'application/pdf' });

// The generated upload sends what onFileSelected emits, so a file PrimeNG refuses must not be
// emitted: why and how at SpiderlyFileComponent.filesSelected.
describe('SpiderlyFileComponent: a file PrimeNG refuses is not emitted', () => {
  let fixture: ComponentFixture<HostComponent>;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [HostComponent, TranslocoTestingModule.forRoot(translocoTesting())],
      providers: [
        provideNoopAnimations(),
        provideHttpClient(),
        { provide: ValidatorAbstractService, useValue: {} },
        { provide: SpiderlyMessageService, useValue: {} },
      ],
    });
  });

  async function render(multiple = false): Promise<void> {
    fixture = TestBed.createComponent(HostComponent);
    fixture.componentInstance.multiple = multiple;
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }

  async function pickFiles(...files: File[]): Promise<void> {
    pick(fixture, ...files);
    await fixture.whenStable();
  }

  const emittedNames = (): string[] =>
    fixture.componentInstance.selected.map((e) => e.file?.name);

  it('emits nothing for a file over maxFileSize', async () => {
    await render();
    await pickFiles(pdf('big.pdf', 1001));
    expect(emittedNames()).toEqual([]);
  });

  it('emits nothing for a file outside acceptedFileTypes', async () => {
    await render();
    await pickFiles(new File([new Uint8Array(10)], 'notes.txt', { type: 'text/plain' }));
    expect(emittedNames()).toEqual([]);
  });

  it('emits a file inside both limits once', async () => {
    await render();
    await pickFiles(pdf('ok.pdf', 1000));
    expect(emittedNames()).toEqual(['ok.pdf']);
  });

  it('with multiple, emits the first valid file of this pick, never an earlier one', async () => {
    await render(true);
    await pickFiles(pdf('first.pdf', 10));
    await pickFiles(pdf('big.pdf', 1001), pdf('second.pdf', 20));
    expect(emittedNames()).toEqual(['first.pdf', 'second.pdf']);
  });

  it('with multiple, emits nothing when every file of this pick is refused', async () => {
    await render(true);
    await pickFiles(pdf('first.pdf', 10));
    await pickFiles(pdf('big.pdf', 1001));
    expect(emittedNames()).toEqual(['first.pdf']);
  });
});

@Component({
  template: `<spiderly-file
    label="Picture"
    [control]="control"
    [name]="name"
    [acceptedFileTypes]="['image/png']"
    (onFileSelected)="selected.push($event)"
  />`,
  imports: [SpiderlyFileComponent],
})
class UploadHostComponent {
  control = new SpiderlyFormControl<string | null>(null);
  name: string | null = 'Red drill';
  selected: SpiderlyFileSelectEvent[] = [];
}

function createHost<T>(host: Type<T>, words: Record<string, string> = {}): ComponentFixture<T> {
  TestBed.configureTestingModule({
    imports: [host, TranslocoTestingModule.forRoot(translocoTesting(words))],
    providers: [
      provideNoopAnimations(),
      provideHttpClient(),
      { provide: ValidatorAbstractService, useValue: {} },
      { provide: SpiderlyMessageService, useValue: {} },
    ],
  });
  return TestBed.createComponent(host);
}

// The generated upload posts the event's formData and sets the answer's url as the value
// (NgDetailsDataGenerator.GetUploadImageMethods).
describe('SpiderlyFileComponent: the upload sends name and shows the stored file', () => {
  let fixture: ComponentFixture<UploadHostComponent>;

  beforeEach(() => {
    fixture = createHost(UploadHostComponent);
  });

  // A whole 1x1 PNG, so the control's getImageDimensions can load it before it emits.
  const onePixelPng = bytesOf(
    'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==',
  );

  async function pickPng(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
    pick(fixture, new File([onePixelPng], 'IMG_0001.png', { type: 'image/png' }));
    await waitForSelected(fixture.componentInstance.selected);
  }

  it("emits the picture's width and height", async () => {
    await pickPng();

    const { width, height } = fixture.componentInstance.selected[0];
    expect({ width, height }).toEqual({ width: 1, height: 1 });
  });

  it('sends the form display name as name, and the file without an id in its name', async () => {
    await pickPng();

    const formData = fixture.componentInstance.selected[0].formData;
    expect(formData.get('name')).toBe('Red drill');
    expect((formData.get('file') as File).name).toBe('IMG_0001.png');
  });

  it('sends no name when the form has none', async () => {
    fixture.componentInstance.name = null;
    await pickPng();

    expect(fixture.componentInstance.selected[0].formData.has('name')).toBe(false);
  });

  it('shows the picture from the url the upload answers', async () => {
    fixture.detectChanges();
    await fixture.whenStable();

    fixture.componentInstance.control.setValue('https://media.example.test/Tool/Picture/red-drill-0123456789abcdef.jpg');
    fixture.detectChanges();

    const img = fixture.debugElement.query(By.css('.image-container img')).nativeElement as HTMLImageElement;
    expect(img.src).toBe('https://media.example.test/Tool/Picture/red-drill-0123456789abcdef.jpg');
  });
});

// A value missing from the input's type stops the compile here. In a template it would not, since
// `ng test` does not check template types.
const tiffFileTypes: SpiderlyFileComponent['acceptedFileTypes'] = ['image/tiff', '.tif', '.tiff'];

@Component({
  template: `<spiderly-file
    label="Picture"
    [acceptedFileTypes]="acceptedFileTypes"
    (onFileSelected)="selected.push($event)"
  />`,
  imports: [SpiderlyFileComponent],
})
class TiffHostComponent {
  acceptedFileTypes = tiffFileTypes;
  selected: SpiderlyFileSelectEvent[] = [];
}

// Chrome does not decode TIFF, but the server does, so the file must still reach the upload.
describe('SpiderlyFileComponent: a picture the browser cannot decode', () => {
  // Spiderly.Shared.Tests/Fixtures/Images/six-by-four.tiff
  const sixByFourTiff = bytesOf(
    'SUkqAAgAAAAKAAABBAABAAAABgAAAAEBBAABAAAABAAAAAIBAwADAAAAhgAAAAMBAwABAAAAAQAAAAYBAwABAAAAAgAAABEBBAABAAAAjAAAABUBAwABAAAAAwAAABYBBAABAAAABAAAABcBBAABAAAASAAAABwBAwABAAAAAQAAAAAAAAAIAAgACADIHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh7IHh4=',
  );

  it('is emitted once, with its formData and no width or height', async () => {
    const fixture = createHost(TiffHostComponent);
    fixture.detectChanges();
    await fixture.whenStable();
    const tiff = new File([sixByFourTiff], 'scan.tiff', { type: 'image/tiff' });

    pick(fixture, tiff);
    const { selected } = fixture.componentInstance;
    await waitForSelected(selected);

    expect(selected.length).toBe(1);
    expect(selected[0].file).toBe(tiff);
    expect((selected[0].formData.get('file') as File).name).toBe('scan.tiff');
    expect(selected[0].width).toBeUndefined();
    expect(selected[0].height).toBeUndefined();
  });
});

// axe's button-name and image-alt rules: each icon-only button and the stored image need a name.
describe('SpiderlyFileComponent: its buttons and image have an accessible name', () => {
  let fixture: ComponentFixture<UploadHostComponent>;

  beforeEach(() => {
    fixture = createHost(UploadHostComponent, { ChooseFile: 'Choose file', Remove: 'Remove' });
  });

  async function render(): Promise<HTMLElement> {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const ariaLabels = (root: HTMLElement): (string | null)[] =>
    Array.from(root.querySelectorAll('button')).map((b) => b.getAttribute('aria-label'));

  it('with no file, names its choose button', async () => {
    const root = await render();
    expect(ariaLabels(root)).toEqual(['Choose file']);
  });

  it('with a stored image, gives the image an alt and names its remove button', async () => {
    await render();
    fixture.componentInstance.control.setValue('https://media.example.test/Tool/Picture/red-drill.jpg');
    const root = await render();

    const img = root.querySelector('.image-container > img') as HTMLImageElement;
    expect(img.alt).toBe('red-drill.jpg');
    expect(ariaLabels(root)).toEqual(['Choose file', 'Remove']);
  });

  it('after a file is picked, names each remove button', async () => {
    await render();
    pick(fixture, new File([new Uint8Array(10)], 'a.png', { type: 'image/png' }));
    const root = await render();

    expect(ariaLabels(root)).toEqual(['Choose file', 'Remove']);
  });
});
