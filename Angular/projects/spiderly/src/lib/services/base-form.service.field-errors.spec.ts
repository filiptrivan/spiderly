import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';

import { SpiderlyFormControl, SpiderlyFormGroup } from '../components/spiderly-form-control/spiderly-form-control';
import { refusal, translocoTesting } from '../testing/spec-support.spec';
import { BaseFormService } from './base-form.service';
import { SpiderlyMessageService } from './spiderly-message.service';
import { ValidatorAbstractService } from './validator-abstract.service';

describe('BaseFormService, a server error on a control', () => {
  let service: BaseFormService;
  let host: HTMLElement;
  let ticketCount: SpiderlyFormControl<number>;
  let zoo: SpiderlyFormGroup;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [TranslocoTestingModule.forRoot(translocoTesting())],
      providers: [
        { provide: SpiderlyMessageService, useValue: jasmine.createSpyObj('messages', ['errorMessage', 'warningMessage']) },
        { provide: ValidatorAbstractService, useValue: {} },
      ],
    });
    service = TestBed.inject(BaseFormService);

    // The control shows on the page, as a Spiderly control component registers it (BaseControl).
    host = document.body.appendChild(document.createElement('div'));
    host.textContent = 'Ticket count';
    ticketCount = new SpiderlyFormControl<number>(120);
    ticketCount.attachHost(host);
    zoo = new SpiderlyFormGroup<any>({ ticketCount });
  });

  afterEach(() => host.remove());

  const refuseTicketCount = () =>
    service.showFieldErrors(zoo, refusal({ '/ticketCount': ['The ticket count is above the capacity.'] }));

  it('stays while the control holds the refused value, as when a blur writes it again', () => {
    refuseTicketCount();

    ticketCount.setValue(120);

    expect(ticketCount.errors?.['_']).toBe('The ticket count is above the capacity.');
    expect(ticketCount.dirty).toBeTrue();
  });

  it('goes at the first change of the value, and does not come back with the refused value', () => {
    refuseTicketCount();

    ticketCount.setValue(80);
    expect(ticketCount.errors).toBeNull();

    ticketCount.setValue(120);
    expect(ticketCount.errors).toBeNull();
  });

  it("lets the control's own validator show its error once the server's error goes", () => {
    ticketCount.validator = (control) => (control.value == null ? { _: 'The ticket count is required.' } : null);
    refuseTicketCount();

    ticketCount.setValue(null);

    expect(ticketCount.errors?.['_']).toBe('The ticket count is required.');
  });

  it("is removed by clearFieldErrors, which runs the control's own validator again", () => {
    refuseTicketCount();

    service.clearFieldErrors(zoo);

    expect(ticketCount.errors).toBeNull();
    expect(zoo.valid).toBeTrue();
  });
});
