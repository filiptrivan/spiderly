import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { of } from 'rxjs';

import { LayoutServiceBase } from '../../../services/app-layout.service.base';
import { AuthServiceBase } from '../../../services/auth.service.base';
import { ConfigServiceBase } from '../../../services/config.service.base';
import { translocoTesting } from '../../../testing/spec-support.spec';
import { SideMenuTopBarComponent } from './sidemenu-topbar.component';

describe('SideMenuTopBarComponent', () => {
  // An icon-only button fails axe's `button-name` rule (WCAG 4.1.2) on every page with the shell.
  it('names the menu button', () => {
    const authService = { user$: of(null) } as unknown as AuthServiceBase;
    const config = { companyName: 'Test' } as ConfigServiceBase;
    TestBed.configureTestingModule({
      imports: [
        SideMenuTopBarComponent,
        TranslocoTestingModule.forRoot(translocoTesting()),
      ],
      providers: [
        provideRouter([]),
        { provide: AuthServiceBase, useValue: authService },
        { provide: ConfigServiceBase, useValue: config },
        {
          provide: LayoutServiceBase,
          useFactory: () => new LayoutServiceBase(null as any, config, authService),
        },
      ],
    });
    const fixture = TestBed.createComponent(SideMenuTopBarComponent);
    fixture.detectChanges();

    const button = (fixture.nativeElement as HTMLElement).querySelector(
      'button.layout-menu-button',
    );

    expect(button?.getAttribute('aria-label') ?? '').not.toBe('');
  });
});
