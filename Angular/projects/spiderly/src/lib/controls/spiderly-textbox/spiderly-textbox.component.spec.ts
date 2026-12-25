import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';

import { SpiderlyFormControl } from '../../components/spiderly-form-control/spiderly-form-control';
import { translocoTesting } from '../../testing/spec-support.spec';
import { SpiderlyTextboxComponent } from './spiderly-textbox.component';

@Component({
  template: `<spiderly-textbox [control]="control" />`,
  imports: [SpiderlyTextboxComponent],
})
class HostComponent {
  control = new SpiderlyFormControl<string>('', { updateOn: 'change' });
}

// axe's label rule: the label must point at its input.
describe('SpiderlyTextboxComponent: its label names its input', () => {
  let fixture: ComponentFixture<HostComponent>;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [HostComponent, TranslocoTestingModule.forRoot(translocoTesting())],
    });
    fixture = TestBed.createComponent(HostComponent);
  });

  it("sets the label's for to the input's id", () => {
    fixture.componentInstance.control.label = 'title';
    fixture.componentInstance.control.labelForDisplay = 'Title';
    fixture.detectChanges();

    const root = fixture.nativeElement as HTMLElement;
    const input = root.querySelector('input')!;
    expect(input.id).toBe('title');
    expect(root.querySelector('label')!.htmlFor).toBe(input.id);
  });
});
