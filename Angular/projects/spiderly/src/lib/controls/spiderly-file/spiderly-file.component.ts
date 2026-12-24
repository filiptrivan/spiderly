import { CommonModule } from '@angular/common';
import { Component, DestroyRef, EventEmitter, Input, OnInit, Output, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule, ReactiveFormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { FileSelectEvent, FileUploadModule } from 'primeng/fileupload';
import { RequiredComponent } from '../../components/required/required.component';
import { SpiderlyButtonComponent } from '../../components/spiderly-buttons/spiderly-button/spiderly-button.component';
import { BaseEntity } from '../../entities/base-entity';
import { buildUploadFormData } from '../../entities/uploaded-file';
import {
  getImageDimensions,
  getMimeTypeForFileName,
  isExcelFileType,
  isFileImageType,
} from '../../services/helper-functions';
import { SpiderlyMessageService } from '../../services/spiderly-message.service';
import { ValidatorAbstractService } from '../../services/validator-abstract.service';
import { BaseControl } from '../base-control';
import { provideSpiderlyScope } from '../../i18n/spiderly-scope';

@Component({
  selector: 'spiderly-file',
  templateUrl: './spiderly-file.component.html',
  providers: [provideSpiderlyScope()],
  styles: [],
  imports: [
    CommonModule,
    ReactiveFormsModule,
    FormsModule,
    FileUploadModule,
    RequiredComponent,
    SpiderlyButtonComponent,
    TranslocoDirective,
  ],
})
export class SpiderlyFileComponent extends BaseControl implements OnInit {
  @Output() onFileSelected = new EventEmitter<SpiderlyFileSelectEvent>();
  @Output() onFileRemoved = new EventEmitter<null>();
  /** The form's display name, sent as the upload's `name` so the file's address is readable. */
  @Input() name: string | null = null;
  @Input() fileData: string;
  @Input() acceptedFileTypes: Array<
    | 'image/*'
    | 'image/png'
    | 'image/jpeg'
    | 'image/webp'
    | 'image/gif'
    | 'image/avif'
    | 'image/svg+xml'
    | '.png'
    | '.jpg'
    | '.jpeg'
    | '.webp'
    | '.gif'
    | '.avif'
    | '.svg'
    | 'application/pdf'
    | '.pdf'
    | 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'
    | 'application/vnd.ms-excel'
    | '.xlsx'
    | '.xls'
    | 'video/*'
    | 'video/mp4'
    | '.mp4'
    | 'audio/*'
    | 'audio/mpeg'
    | '.mp3'
    | 'application/zip'
    | '.zip'
    | 'text/csv'
    | '.csv'
  > = ['image/*'];
  @Input() required: boolean; // It's okay for this control, because for the custom uploads where we are not initializing the control from the backend, there is no need for formControl.
  @Input() multiple: boolean = false;
  @Input() isUrlFileData: boolean = true;
  @Input() imageWidth: number = 0;
  @Input() imageHeight: number = 0;
  @Input() maxFileSize: number = 20_000_000;

  acceptedFileTypesCommaSeparated: string;
  existingFileUrl: string | null = null;
  existingFileIsImage: boolean = false;
  existingFileName: string = '';
  @Input() files: File[] = [];
  private readonly destroyRef = inject(DestroyRef);

  constructor(
    protected override translocoService: TranslocoService,
    private messageService: SpiderlyMessageService,
    private validatorService: ValidatorAbstractService,
  ) {
    super(translocoService);
  }

  override ngOnInit() {
    if (this.control?.value != null && this.fileData != null) {
      if (this.isUrlFileData) {
        this.setExistingFileUrl(this.fileData);
      } else {
        const file = this.getFileFromBase64(this.fileData);
        this.files.push(file);
      }
    }

    this.acceptedFileTypesCommaSeparated = this.acceptedFileTypes.join(',');

    // The generated upload sets the answer's `url` as the value: the control then shows the stored
    // file, which the server's Upload rule may have converted or turned upright.
    this.control?.valueChanges
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((value) => {
        if (this.isUrlFileData && typeof value === 'string' && value !== '')
          this.setExistingFileUrl(value);
      });

    super.ngOnInit();
  }

  filesSelected(event: FileSelectEvent) {
    // `files` is every file picked, `currentFiles` only those that passed PrimeNG's
    // [maxFileSize] and [accept] checks, plus, with [multiple], the ones picked before.
    // A refused file is not emitted, so the generated upload never sends it (spiderly#481).
    const file = Array.from(event.files).find((f) =>
      event.currentFiles.includes(f),
    );
    if (file == null) return;

    this.existingFileUrl = null;

    if (
      this.isFileImageType(file.type) &&
      this.hasImageDimensionConstraints()
    ) {
      this.files = [];
      this.validatorService
        .validateImageDimensions(file, this.imageWidth, this.imageHeight)
        .then((result) => {
          if (result.isValid) {
            this.files = [file];
            this.emitFileSelected(file);
          } else {
            this.messageService.errorMessage(result.errors.join('\n'));
          }
        });
    } else {
      this.emitFileSelected(file);
    }
  }

  private async emitFileSelected(file: File): Promise<void> {
    const formData = buildUploadFormData(file, this.name);

    let width: number | undefined;
    let height: number | undefined;

    if (this.isFileImageType(file.type)) {
      const dimensions = await getImageDimensions(file);
      width = dimensions.width;
      height = dimensions.height;
    }

    this.onFileSelected.next(
      new SpiderlyFileSelectEvent({ file, formData, width, height }),
    );
  }

  private hasImageDimensionConstraints(): boolean {
    return this.imageWidth > 0 || this.imageHeight > 0;
  }

  choose(event, chooseCallback) {
    chooseCallback();
  }

  fileRemoved(removeFileCallback, index: number) {
    removeFileCallback(index);
    this.clearFile();
  }

  removeExistingFile() {
    this.existingFileUrl = null;
    this.clearFile();
  }

  private clearFile() {
    this.control?.setValue(null);
    this.onFileRemoved.next(null);
  }

  private setExistingFileUrl(url: string) {
    this.existingFileUrl = url;
    this.existingFileName = url.split('/').pop()?.split('?')[0] ?? '';
    const mimeType = getMimeTypeForFileName(this.existingFileName);
    this.existingFileIsImage = isFileImageType(mimeType);
  }

  getFileFromBase64(base64String: string) {
    const [header, base64Content] = base64String.split(';base64,');
    const fileName = header.split('=')[1];
    const mimeType = getMimeTypeForFileName(fileName);

    const byteCharacters = atob(base64Content);
    const byteNumbers = new Uint8Array(byteCharacters.length);

    for (let i = 0; i < byteCharacters.length; i++) {
      byteNumbers[i] = byteCharacters.charCodeAt(i);
    }

    const blob = new Blob([byteNumbers], { type: mimeType });
    const file = new File([blob], fileName, { type: mimeType });

    return file;
  }

  isFileImageType(mimeType: string): boolean {
    return isFileImageType(mimeType);
  }

  isExcelFileType(mimeType: string): boolean {
    return isExcelFileType(mimeType);
  }
}

export class SpiderlyFileSelectEvent extends BaseEntity {
  file?: File;
  formData?: FormData;
  width?: number;
  height?: number;

  constructor({
    file,
    formData,
    width,
    height,
  }: {
    file?: File;
    formData?: FormData;
    width?: number;
    height?: number;
  } = {}) {
    super();

    this.file = file;
    this.formData = formData;
    this.width = width;
    this.height = height;
  }

  static readonly typeName = 'SpiderlyFileSelectEvent' as const;
}
