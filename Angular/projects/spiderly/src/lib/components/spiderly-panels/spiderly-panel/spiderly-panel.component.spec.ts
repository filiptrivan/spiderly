import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { TranslocoTestingModule } from '@jsverse/transloco';

import { labelTextOf, translocoTesting } from '../../../testing/spec-support.spec';
import { SpiderlyPanelsModule } from '../spiderly-panels.module';

@Component({
  template: `
    <spiderly-panel [toggleable]="toggleable" [toggler]="toggler">
      <panel-header title="Media" />
      <panel-body>Body</panel-body>
    </spiderly-panel>
  `,
  imports: [SpiderlyPanelsModule],
})
class HostComponent {
  toggleable = true;
  toggler: 'header' | 'icon' = 'icon';
}

/** The buttons a person meets: PrimeNG's own toggle stays in the DOM, hidden. */
const visibleButtons = (fixture: ComponentFixture<unknown>): HTMLElement[] =>
  Array.from(
    (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>('button, [role="button"]'),
  ).filter((button) => button.checkVisibility());

describe('SpiderlyPanelComponent: the toggle', () => {
  let fixture: ComponentFixture<HostComponent>;

  function render(inputs: Partial<HostComponent>): void {
    fixture = TestBed.createComponent(HostComponent);
    Object.assign(fixture.componentInstance, inputs);
    fixture.detectChanges();
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [TranslocoTestingModule.forRoot(translocoTesting())],
      providers: [provideNoopAnimations()],
    });
  });

  it('is one button, and the title of the panel is its name', () => {
    render({});

    expect(visibleButtons(fixture).map(labelTextOf)).toEqual(['Media']);
  });

  for (const toggler of ['icon', 'header'] as const) {
    it(`with toggler '${toggler}', a click collapses the panel and a second click opens it`, async () => {
      render({ toggler });
      const button = visibleButtons(fixture)[0];
      const content = document.getElementById(button.getAttribute('aria-controls')!)!;
      const state = () => ({
        expanded: button.getAttribute('aria-expanded'),
        hidden: content.getAttribute('aria-hidden'),
      });
      const click = async () => {
        button.click();
        fixture.detectChanges();
        await fixture.whenStable();
      };

      expect(state()).toEqual({ expanded: 'true', hidden: 'false' });
      await click();
      expect(state()).toEqual({ expanded: 'false', hidden: 'true' });
      await click();
      expect(state()).toEqual({ expanded: 'true', hidden: 'false' });
    });
  }

  it('is absent from a panel that does not toggle', () => {
    render({ toggleable: false });

    expect(visibleButtons(fixture)).toEqual([]);
  });
});
