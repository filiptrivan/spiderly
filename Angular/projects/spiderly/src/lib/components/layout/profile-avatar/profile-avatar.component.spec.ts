import {
  ComponentFixture,
  fakeAsync,
  flush,
  TestBed,
} from '@angular/core/testing';
import { NavigationEnd, provideRouter, Router } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { config as rxjsConfig, map, of, Subject } from 'rxjs';

import { InitTopBarData } from '../../../entities/init-top-bar-data';
import { UserBase } from '../../../entities/security-entities';
import { LayoutServiceBase } from '../../../services/app-layout.service.base';
import { AuthServiceBase } from '../../../services/auth.service.base';
import { ConfigServiceBase } from '../../../services/config.service.base';
import { translocoTesting } from '../../../testing/spec-support.spec';
import { ProfileAvatarComponent } from './profile-avatar.component';

class NoProfilePageLayoutService extends LayoutServiceBase {
  override initTopBarData = () =>
    this.authService.user$.pipe(
      map(
        (currentUser) =>
          new InitTopBarData({
            userProfilePath: '',
            showProfileIcon: true,
            currentUser,
          }),
      ),
    );
}

const user = { id: 7, email: 'ana@example.com' } as UserBase;

function render(
  layoutServiceClass: typeof LayoutServiceBase,
  inputs: Partial<
    Pick<ProfileAvatarComponent, 'menuItems' | 'routeOnLargeProfileAvatarClick'>
  > = {},
  signedInUser: UserBase = user,
): ComponentFixture<ProfileAvatarComponent> {
  const authService = {
    user$: of(signedInUser),
    logout: jasmine.createSpy('logout'),
  } as unknown as AuthServiceBase;
  const config = { companyName: 'Test' } as ConfigServiceBase;

  TestBed.configureTestingModule({
    imports: [
      ProfileAvatarComponent,
      TranslocoTestingModule.forRoot(
        translocoTesting({ YourProfile: 'Your profile', Logout: 'Logout' }),
      ),
    ],
    providers: [
      provideRouter([]),
      { provide: AuthServiceBase, useValue: authService },
      { provide: ConfigServiceBase, useValue: config },
      {
        provide: LayoutServiceBase,
        useFactory: () =>
          new layoutServiceClass(null as any, config, authService),
      },
    ],
  });

  const fixture = TestBed.createComponent(ProfileAvatarComponent);
  for (const [name, value] of Object.entries(inputs)) {
    fixture.componentRef.setInput(name, value);
  }
  fixture.detectChanges();
  return fixture;
}

describe('ProfileAvatarComponent — the user details page entry', () => {
  function openDropdown(fixture: ComponentFixture<ProfileAvatarComponent>) {
    TestBed.inject(LayoutServiceBase).showProfileDropdownSidebar();
    fixture.detectChanges();
  }

  const el = (fixture: ComponentFixture<ProfileAvatarComponent>) =>
    fixture.nativeElement as HTMLElement;

  const entries = (fixture: ComponentFixture<ProfileAvatarComponent>) =>
    Array.from(el(fixture).querySelectorAll<HTMLElement>('.hover-card'));

  const entryLabels = (fixture: ComponentFixture<ProfileAvatarComponent>) =>
    entries(fixture).map((entry) => entry.textContent!.trim());

  const largeAvatar = (fixture: ComponentFixture<ProfileAvatarComponent>) =>
    el(fixture).querySelector('p-avatar[size="xlarge"]') as HTMLElement;

  it('with an empty userProfilePath, draws no "Your profile" entry, and the large avatar navigates nowhere', () => {
    const fixture = render(NoProfilePageLayoutService);
    const navigate = spyOn(TestBed.inject(Router), 'navigateByUrl');
    openDropdown(fixture);

    expect(entryLabels(fixture)).toEqual(['Logout']);

    largeAvatar(fixture).click();

    expect(navigate).not.toHaveBeenCalled();
    expect(largeAvatar(fixture).style.cursor).toBe('');
  });

  it('with the default userProfilePath, draws "Your profile", and the large avatar opens that path', () => {
    const fixture = render(LayoutServiceBase);
    const navigate = spyOn(TestBed.inject(Router), 'navigateByUrl');
    openDropdown(fixture);

    expect(entryLabels(fixture)).toEqual(['Your profile', 'Logout']);

    largeAvatar(fixture).click();

    expect(navigate).toHaveBeenCalledOnceWith('/administration/users/7');
    expect(largeAvatar(fixture).style.cursor).toBe('pointer');
  });

  it('"Your profile" opens the path even when the large avatar does not route', () => {
    const fixture = render(LayoutServiceBase, {
      routeOnLargeProfileAvatarClick: false,
    });
    const navigate = spyOn(TestBed.inject(Router), 'navigateByUrl');
    openDropdown(fixture);

    largeAvatar(fixture).click();
    expect(navigate).not.toHaveBeenCalled();

    entries(fixture)[0].click();
    expect(navigate).toHaveBeenCalledOnceWith('/administration/users/7');
  });

  it("an app's own menuItems replace the default entries", () => {
    const fixture = render(LayoutServiceBase, {
      menuItems: [{ label: 'Settings', icon: 'pi-cog' }],
    });
    openDropdown(fixture);

    expect(entryLabels(fixture)).toEqual(['Settings']);
  });
});

describe('ProfileAvatarComponent — teardown and a user with no email', () => {
  it('after it is destroyed, a NavigationEnd no longer closes the dropdown', () => {
    const routerEvents = new Subject<NavigationEnd>();
    TestBed.overrideProvider(Router, {
      useFactory: () => ({ events: routerEvents }),
    });
    const fixture = render(LayoutServiceBase);
    const layoutService = TestBed.inject(LayoutServiceBase);

    layoutService.state.profileDropdownSidebarVisible = true;
    routerEvents.next(new NavigationEnd(1, '/a', '/a'));
    expect(layoutService.state.profileDropdownSidebarVisible).toBeFalse();

    fixture.destroy();
    layoutService.state.profileDropdownSidebarVisible = true;
    routerEvents.next(new NavigationEnd(2, '/b', '/b'));

    expect(layoutService.state.profileDropdownSidebarVisible).toBeTrue();
  });

  it('draws a signed-in user with no email with an empty label, and rxjs reports no unhandled error', fakeAsync(() => {
    const onUnhandledError = jasmine.createSpy('onUnhandledError');
    const previous = rxjsConfig.onUnhandledError;
    rxjsConfig.onUnhandledError = onUnhandledError;
    try {
      const fixture = render(LayoutServiceBase, {}, {
        id: 7,
        email: null,
      } as unknown as UserBase);
      flush();

      expect(onUnhandledError).not.toHaveBeenCalled();
      fixture.detectChanges();
      const avatar = (fixture.nativeElement as HTMLElement).querySelector(
        'p-avatar',
      ) as HTMLElement;
      expect(avatar).not.toBeNull();
      expect(avatar.textContent!.trim()).toBe('');
      expect(fixture.componentInstance.currentUser.id).toBe(7);
    } finally {
      rxjsConfig.onUnhandledError = previous;
    }
  }));
});
