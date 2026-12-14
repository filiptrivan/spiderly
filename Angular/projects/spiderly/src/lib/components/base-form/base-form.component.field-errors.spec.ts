import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ChangeDetectorRef, Component, KeyValueDiffers, inject } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { ActivatedRoute, Router, provideRouter } from '@angular/router';
import { TranslocoService, TranslocoTestingModule } from '@jsverse/transloco';

import { SpiderlyTextboxComponent } from '../../controls/spiderly-textbox/spiderly-textbox.component';
import { BaseEntity } from '../../entities/base-entity';
import { AuthServiceBase } from '../../services/auth.service.base';
import { BaseFormService } from '../../services/base-form.service';
import { SpiderlyMessageService } from '../../services/spiderly-message.service';
import { ValidatorAbstractService } from '../../services/validator-abstract.service';
import { translocoTesting } from '../../testing/spec-support.spec';
import { NgxSpinnerService } from 'ngx-spinner';

import { httpLoadingInterceptor } from '../../interceptors/http-loading.interceptor';
import { jsonHttpInterceptor } from '../../interceptors/json-parser.interceptor';
import { jwtInterceptor } from '../../interceptors/jwt.interceptor';
import { unauthorizedInterceptor } from '../../interceptors/unauthorized.interceptor';
import { ConfigServiceBase } from '../../services/config.service.base';
import { BaseFormComponent } from './base-form.component';

// Mirror generated SaveBody classes: a main DTO and an ordered list of children.
class ZooDTO extends BaseEntity {
  name?: string;
  description?: string;
  static readonly typeName = 'ZooDTO';
  static readonly schema = { name: { type: 'string' }, description: { type: 'string' } };
}

class AnimalSaveBodyDTO extends BaseEntity {
  name?: string;
  static readonly typeName = 'AnimalSaveBodyDTO';
  static readonly schema = { name: { type: 'string' } };
}

class ZooSaveBodyDTO extends BaseEntity {
  zooDTO?: ZooDTO;
  orderedAnimalsSaveBodyDTO?: AnimalSaveBodyDTO[];
  static readonly typeName = 'ZooSaveBodyDTO';
  static readonly schema = {
    zooDTO: { type: 'ZooDTO', nestedConstructor: ZooDTO, isSaveBodyMainDTO: true },
    orderedAnimalsSaveBodyDTO: { type: 'AnimalSaveBodyDTO[]', nestedConstructor: AnimalSaveBodyDTO },
  };
}

// The zoo's description is in the form but on no control component, as a field a page does not show.
@Component({
  template: `
    <spiderly-textbox [control]="parentFormGroup.controls.zooDTO.controls.name" />
    <div style="height: 3000px"></div>
    <spiderly-textbox [control]="getFormArrayControlByIndex('name', parentFormGroup.controls.orderedAnimalsSaveBodyDTO, 0)" />
  `,
  imports: [SpiderlyTextboxComponent],
})
class ZooFormComponent extends BaseFormComponent<any, ZooSaveBodyDTO> {
  constructor() {
    super(
      inject(KeyValueDiffers),
      inject(HttpClient),
      inject(SpiderlyMessageService),
      inject(ChangeDetectorRef),
      inject(Router),
      inject(ActivatedRoute),
      inject(TranslocoService),
      inject(BaseFormService),
    );
    this.saveBodyClass = ZooSaveBodyDTO;
    this.mainUIFormClass = ZooSaveBodyDTO;
    this.parentFormGroup.saveObservableMethod = (saveBody) => this.http.put('/api/Zoo/Save', saveBody);
    this.baseFormService.initFormGroup(this.parentFormGroup, ZooSaveBodyDTO, {
      zooDTO: { name: 'City Zoo', description: '' },
      orderedAnimalsSaveBodyDTO: [{ name: 'Lion' }],
    });
  }
}

describe('BaseFormComponent, a refused save', () => {
  let fixture: ComponentFixture<ZooFormComponent>;
  let form: ZooFormComponent;
  let backend: HttpTestingController;
  let messageService: { errorMessage: jasmine.Spy; warningMessage: jasmine.Spy; successMessage: jasmine.Spy };

  beforeEach(() => {
    spyOn(console, 'error');
    messageService = {
      errorMessage: jasmine.createSpy('errorMessage'),
      warningMessage: jasmine.createSpy('warningMessage'),
      successMessage: jasmine.createSpy('successMessage'),
    };
    TestBed.configureTestingModule({
      imports: [ZooFormComponent, TranslocoTestingModule.forRoot(translocoTesting())],
      providers: [
        provideNoopAnimations(),
        provideRouter([]),
        // The library's interceptors in the order of the app template (AngularAppTemplate), so the
        // toast is shown after the form has claimed its errors through the whole chain.
        provideHttpClient(
          withInterceptors([httpLoadingInterceptor, jsonHttpInterceptor, jwtInterceptor, unauthorizedInterceptor]),
        ),
        provideHttpClientTesting(),
        { provide: SpiderlyMessageService, useValue: messageService },
        { provide: AuthServiceBase, useValue: { refreshTokenIfExpiring: () => null } },
        { provide: ConfigServiceBase, useValue: { apiUrl: '/api' } },
        { provide: NgxSpinnerService, useValue: { show: () => null, hide: () => null } },
        { provide: ValidatorAbstractService, useValue: { setValidator: () => null, setFormArrayValidator: () => null } },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(ZooFormComponent);
    form = fixture.componentInstance;
    document.body.appendChild(fixture.nativeElement);
    fixture.detectChanges();
  });

  afterEach(() => {
    backend.verify();
    fixture.nativeElement.remove();
  });

  const refuse = (fieldErrors: Record<string, string[]>) => {
    form.onSave();
    backend
      .expectOne('/api/Zoo/Save')
      .flush(
        { statusCode: 422, message: 'Validation failed', errorCode: 'validation_failed', fieldErrors },
        { status: 422, statusText: 'Unprocessable Entity' },
      );
    fixture.detectChanges();
  };

  const textboxes = (): HTMLElement[] => Array.from(fixture.nativeElement.querySelectorAll('spiderly-textbox'));
  const errorUnder = (textbox: HTMLElement): string | undefined =>
    textbox.querySelector('.spiderly-error-message')?.textContent?.trim();

  it('shows an error under the control at its pointer, with no toast, and clears it when the control changes', () => {
    refuse({ '/orderedAnimalsSaveBodyDTO/0/name': ['The name Lion is taken by another animal.'] });

    const animalName = textboxes()[1];
    expect(errorUnder(animalName)).toBe('The name Lion is taken by another animal.');
    expect(animalName.querySelector('input')!.classList).toContain('ng-invalid');
    expect(errorUnder(textboxes()[0])).toBeUndefined();
    expect(messageService.errorMessage).not.toHaveBeenCalled();

    form.parentFormGroup.controls.orderedAnimalsSaveBodyDTO.at(0).get('name')!.setValue('Tiger');
    fixture.detectChanges();

    expect(errorUnder(animalName)).toBeUndefined();
  });

  it('keeps the error while the control holds the refused value, as when a blur writes it again', () => {
    refuse({ '/zooDTO/name': ['The name is taken.'] });

    form.parentFormGroup.controls.zooDTO.controls.name.setValue('City Zoo');
    fixture.detectChanges();

    expect(errorUnder(textboxes()[0])).toBe('The name is taken.');
    expect(textboxes()[0].querySelector('input')!.classList).toContain('p-invalid');
  });

  it('does not show the error again when the value comes back to the refused one', () => {
    refuse({ '/zooDTO/name': ['The name is taken.'] });
    const name = form.parentFormGroup.controls.zooDTO.controls.name;

    name.setValue('Zoo Park');
    name.setValue('City Zoo');
    fixture.detectChanges();

    expect(errorUnder(textboxes()[0])).toBeUndefined();
  });

  it("shows the control's own validator error once the server's error goes", () => {
    const name = form.parentFormGroup.controls.zooDTO.controls.name;
    name.validator = (control) => (control.value ? null : { _: 'The name is required.' });
    refuse({ '/zooDTO/name': ['The name is taken.'] });

    name.setValue('');
    fixture.detectChanges();

    expect(errorUnder(textboxes()[0])).toBe('The name is required.');
  });

  it('shows an error with no control on the page in the toast, named by its field', () => {
    refuse({
      '/zooDTO/name': ['The name is taken.'],
      '/zooDTO/description': ['The picture has no readable size.'],
    });

    expect(errorUnder(textboxes()[0])).toBe('The name is taken.');
    expect(messageService.errorMessage).toHaveBeenCalledOnceWith('Description: The picture has no readable size.');
  });

  it('shows an error in the toast when its control is in a hidden part of the page', () => {
    textboxes()[0].style.display = 'none';

    refuse({ '/zooDTO/name': ['The name is taken.'] });

    expect(errorUnder(textboxes()[0])).toBeUndefined();
    expect(messageService.errorMessage).toHaveBeenCalledOnceWith('Name: The name is taken.');
  });

  it('focuses the control of the first error on the page, whatever the order of the answer', () => {
    refuse({
      '/orderedAnimalsSaveBodyDTO/0/name': ['The name Lion is taken by another animal.'],
      '/zooDTO/name': ['The name is taken.'],
    });

    expect(document.activeElement).toBe(textboxes()[0].querySelector('input'));
  });

  it('sends the next save with the server errors of the last one cleared', () => {
    refuse({ '/zooDTO/name': ['The name is taken.'] });

    form.onSave();

    const next = backend.expectOne('/api/Zoo/Save');
    expect(form.parentFormGroup.controls.zooDTO.controls.name.errors).toBeNull();
    next.flush(null, { status: 503, statusText: 'Service Unavailable' });
  });
});
