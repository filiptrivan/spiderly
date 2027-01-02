import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { provideRouter } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { of } from 'rxjs';

import { ApiSecurityService } from '../../../services/api.service.security';
import { LayoutServiceBase } from '../../../services/app-layout.service.base';
import { AuthServiceBase } from '../../../services/auth.service.base';
import { ConfigServiceBase } from '../../../services/config.service.base';
import { renderRows, translocoTesting } from '../../../testing/spec-support.spec';
import { SidebarMenuComponent, SpiderlyMenuItem } from './sidebar-menu.component';

function render(items: SpiderlyMenuItem[]): ComponentFixture<SidebarMenuComponent> {
  const authService = {
    currentUserPermissionCodes$: of([]),
  } as unknown as AuthServiceBase;
  const config = {} as ConfigServiceBase;
  TestBed.configureTestingModule({
    imports: [SidebarMenuComponent, TranslocoTestingModule.forRoot(translocoTesting())],
    providers: [
      provideNoopAnimations(),
      provideRouter([]),
      { provide: AuthServiceBase, useValue: authService },
      {
        provide: LayoutServiceBase,
        useFactory: () => new LayoutServiceBase(null as any, config, authService),
      },
      { provide: ApiSecurityService, useValue: {} },
      { provide: ConfigServiceBase, useValue: config },
    ],
  });
  const fixture = TestBed.createComponent(SidebarMenuComponent);
  fixture.componentInstance.menu = [{ label: 'Root section', items }];
  fixture.detectChanges();
  return fixture;
}

/** The element a person clicks for the entry with this label, inside the root section. */
function entry(fixture: ComponentFixture<unknown>, label: string): HTMLElement {
  const labels = (fixture.nativeElement as HTMLElement).querySelectorAll(
    'ul ul .layout-menuitem-text',
  );
  return Array.from(labels).find((text) => text.textContent!.trim() === label)!.parentElement!;
}

describe('SidebarMenuComponent', () => {
  // A script cannot send a real key, so these specs pin the native button that gets Enter and Space.
  describe('a group', () => {
    const group = (): SpiderlyMenuItem => ({
      label: 'Group',
      items: [{ label: 'Child', routerLink: ['/child'] }],
    });

    it('is a button that says it is closed', () => {
      const element = entry(render([group()]), 'Group');

      expect(element.tagName).toBe('BUTTON');
      expect(element.getAttribute('type')).toBe('button');
      expect(element.getAttribute('aria-expanded')).toBe('false');
    });

    it('opens on a click and closes on the next one', async () => {
      const fixture = render([group()]);
      const element = entry(fixture, 'Group');
      const children = element.parentElement!.querySelector('ul')!;

      element.click();
      await renderRows(fixture);
      expect(element.getAttribute('aria-expanded')).toBe('true');
      expect(children.offsetHeight).toBeGreaterThan(0);

      element.click();
      await renderRows(fixture);
      expect(element.getAttribute('aria-expanded')).toBe('false');
      expect(children.offsetHeight).toBe(0);
    });
  });

  it('draws an entry with only a command as a button that runs the command', () => {
    const command = jasmine.createSpy('command');
    const item: SpiderlyMenuItem = { label: 'Command', command };
    const element = entry(render([item]), 'Command');

    expect(element.tagName).toBe('BUTTON');
    expect(element.hasAttribute('aria-expanded')).toBe(false);

    element.click();
    expect(command).toHaveBeenCalledOnceWith(jasmine.objectContaining({ item }));
  });

  it('draws an entry with a url or a routerLink as a link', () => {
    const fixture = render([
      { label: 'Url', url: 'https://example.com/' },
      { label: 'Route', routerLink: ['/route'] },
    ]);

    expect(entry(fixture, 'Url').tagName).toBe('A');
    expect(entry(fixture, 'Url').getAttribute('href')).toBe('https://example.com/');
    expect(entry(fixture, 'Route').tagName).toBe('A');
    expect(entry(fixture, 'Route').getAttribute('href')).toBe('/route');
  });
});
