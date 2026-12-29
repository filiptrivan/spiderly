import {
  ComponentFixture,
  fakeAsync,
  flush,
  TestBed,
} from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { config as rxjsConfig, map, of } from 'rxjs';

import { InitTopBarData } from '../../../entities/init-top-bar-data';
import { UserBase } from '../../../entities/security-entities';
import { LayoutServiceBase } from '../../../services/app-layout.service.base';
import { AuthServiceBase } from '../../../services/auth.service.base';
import { ConfigServiceBase } from '../../../services/config.service.base';
import { translocoTesting } from '../../../testing/spec-support.spec';
import { ProfileAvatarComponent } from './profile-avatar.component';

/** A layout service whose `initTopBarData` differs from an app's usual one by `data`. */
const layoutServiceWith = (
  data: Partial<InitTopBarData>,
): typeof LayoutServiceBase =>
  class extends LayoutServiceBase {
    override initTopBarData = () =>
      this.authService.user$.pipe(
        map(
          (currentUser) =>
            new InitTopBarData({
              userProfilePath: '/profile',
              showProfileIcon: true,
              currentUser,
              ...data,
            }),
        ),
      );
  };

const NoProfilePageLayoutService = layoutServiceWith({ userProfilePath: '' });

const user = { id: 7, email: 'ana@example.com' } as UserBase;

function render(
  layoutServiceClass: typeof LayoutServiceBase,
  {
    inputs = {},
    signedInUser = user,
  }: {
    inputs?: Partial<
      Pick<
        ProfileAvatarComponent,
        'menuItems' | 'routeOnLargeProfileAvatarClick'
      >
    >;
    signedInUser?: UserBase;
  } = {},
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
      provideRouter([{ path: '**', children: [] }]),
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

function openDropdown(fixture: ComponentFixture<ProfileAvatarComponent>) {
  TestBed.inject(LayoutServiceBase).showProfileDropdownSidebar();
  fixture.detectChanges();
}

const el = (fixture: ComponentFixture<ProfileAvatarComponent>) =>
  fixture.nativeElement as HTMLElement;

const entries = (fixture: ComponentFixture<ProfileAvatarComponent>) =>
  Array.from(el(fixture).querySelectorAll<HTMLElement>('.hover-card'));

/** The element that draws the small avatar of the top bar. */
const avatarTrigger = (fixture: ComponentFixture<ProfileAvatarComponent>) =>
  el(fixture).querySelector('p-avatar:not([size])')!
    .parentElement as HTMLElement;

describe('ProfileAvatarComponent — the user details page entry', () => {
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
      inputs: { routeOnLargeProfileAvatarClick: false },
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
      inputs: { menuItems: [{ label: 'Settings', icon: 'pi-cog' }] },
    });
    openDropdown(fixture);

    expect(entryLabels(fixture)).toEqual(['Settings']);
  });
});

describe('ProfileAvatarComponent — the dropdown on navigation', () => {
  it('a navigation closes the open dropdown, and none does after the avatar is destroyed', async () => {
    const fixture = render(LayoutServiceBase);
    const layoutService = TestBed.inject(LayoutServiceBase);
    const router = TestBed.inject(Router);

    layoutService.state.profileDropdownSidebarVisible = true;
    await router.navigateByUrl('/a');
    expect(layoutService.state.profileDropdownSidebarVisible).toBeFalse();

    fixture.destroy();
    layoutService.state.profileDropdownSidebarVisible = true;
    await router.navigateByUrl('/b');

    expect(layoutService.state.profileDropdownSidebarVisible).toBeTrue();
  });
});

describe('ProfileAvatarComponent — the avatar label', () => {
  it('a signed-in user with no email gets an empty label, and rxjs reports no unhandled error', fakeAsync(() => {
    const onUnhandledError = jasmine.createSpy('onUnhandledError');
    const previous = rxjsConfig.onUnhandledError;
    rxjsConfig.onUnhandledError = onUnhandledError;
    try {
      const fixture = render(LayoutServiceBase, {
        signedInUser: { ...user, email: null } as unknown as UserBase,
      });
      flush();
      fixture.detectChanges();

      expect(onUnhandledError).not.toHaveBeenCalled();
      const avatar = (fixture.nativeElement as HTMLElement).querySelector(
        'p-avatar',
      ) as HTMLElement;
      expect(avatar).not.toBeNull();
      expect(avatar.textContent!.trim()).toBe('');
    } finally {
      rxjsConfig.onUnhandledError = previous;
    }
  }));
});

// Karma sends no real Tab key, so an enabled native button that takes focus stands for it.
describe('ProfileAvatarComponent — the keyboard', () => {
  function expectKeyboardButton(element: HTMLElement) {
    expect(element.matches('button[type="button"]:enabled')).toBeTrue();
    element.focus();
    expect(document.activeElement).toBe(element);
  }

  it('the avatar is a named button that takes focus', () => {
    const avatar = avatarTrigger(render(LayoutServiceBase));

    expectKeyboardButton(avatar);
    expect(avatar.getAttribute('aria-label')).toBe('Your profile');
  });

  it('a click on the avatar opens the dropdown, a second click closes it, and aria-expanded tells which', () => {
    const fixture = render(LayoutServiceBase);
    const avatar = avatarTrigger(fixture);
    expect(entries(fixture).length).toBe(0);
    expect(avatar.getAttribute('aria-expanded')).toBe('false');

    avatar.click();
    fixture.detectChanges();
    expect(entries(fixture).length).toBe(2);
    expect(avatar.getAttribute('aria-expanded')).toBe('true');

    avatar.click();
    fixture.detectChanges();
    expect(entries(fixture).length).toBe(0);
    expect(avatar.getAttribute('aria-expanded')).toBe('false');
  });

  it('"Logout" is a button that takes focus, and its click signs the user out', () => {
    const fixture = render(NoProfilePageLayoutService);
    openDropdown(fixture);
    const [logout] = entries(fixture);

    expectKeyboardButton(logout);
    logout.click();

    expect(TestBed.inject(AuthServiceBase).logout).toHaveBeenCalledTimes(1);
  });

  it("an entry of an app's own menuItems is a button, and its click calls the item's onClick", () => {
    const onClick = jasmine.createSpy('onClick');
    const fixture = render(LayoutServiceBase, {
      inputs: { menuItems: [{ label: 'Settings', icon: 'pi-cog', onClick }] },
    });
    openDropdown(fixture);
    const [settings] = entries(fixture);

    expectKeyboardButton(settings);
    settings.click();

    expect(onClick).toHaveBeenCalledTimes(1);
  });

  it('an app that hides the profile icon gets no avatar button', () => {
    const fixture = render(layoutServiceWith({ showProfileIcon: false }));

    openDropdown(fixture);

    expect(entries(fixture).length).toBe(2);
    expect(Array.from(el(fixture).querySelectorAll('button'))).toEqual(
      entries(fixture) as HTMLButtonElement[],
    );
  });

  it("neither button shows the browser's own button style", () => {
    const fixture = render(LayoutServiceBase);
    openDropdown(fixture);
    const avatar = getComputedStyle(avatarTrigger(fixture));
    const entry = getComputedStyle(entries(fixture)[0]);

    for (const style of [avatar, entry]) {
      expect(style.borderWidth).toBe('0px');
      expect(style.backgroundColor).toBe('rgba(0, 0, 0, 0)');
    }
    expect(avatar.padding).toBe('0px');
    expect(entry.padding).toBe('10px');
    expect(entry.textAlign).toBe('left');
  });
});
