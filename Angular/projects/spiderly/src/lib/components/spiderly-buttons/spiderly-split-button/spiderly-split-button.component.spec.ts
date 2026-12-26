import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideNoopAnimations } from '@angular/platform-browser/animations';

import { SpiderlySplitButtonComponent } from './spiderly-split-button.component';

@Component({
  template: `<spiderly-split-button icon="pi pi-plus" ariaLabel="Add" [dropdownItems]="[]" />`,
  imports: [SpiderlySplitButtonComponent],
})
class HostComponent {}

// axe's button-name rule: a split button with only an icon needs a name.
describe('SpiderlySplitButtonComponent: its ariaLabel names its main button', () => {
  it('gives the main button the ariaLabel', () => {
    TestBed.configureTestingModule({
      imports: [HostComponent],
      providers: [provideRouter([]), provideNoopAnimations()],
    });
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();

    const main = (fixture.nativeElement as HTMLElement).querySelector('button')!;
    expect(main.getAttribute('aria-label')).toBe('Add');
  });
});
