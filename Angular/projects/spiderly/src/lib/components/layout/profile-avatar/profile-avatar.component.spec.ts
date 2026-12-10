import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { map, of } from 'rxjs';

import { InitTopBarData } from '../../../entities/init-top-bar-data';
import { UserBase } from '../../../entities/security-entities';
import { LayoutServiceBase } from '../../../services/app-layout.service.base';
import { AuthServiceBase } from '../../../services/auth.service.base';
import { ConfigServiceBase } from '../../../services/config.service.base';
import { translocoTesting } from '../../../testing/spec-support.spec';
import { ProfileAvatarComponent } from './profile-avatar.component';

// An app with no user details page gives `initTopBarData` an empty `userProfilePath`.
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

describe('ProfileAvatarComponent — the user details page entry', () => {
  const user = { id: 7, email: 'ana@example.com' } as UserBase;

  function render(
    layoutServiceClass: typeof LayoutServiceBase,
  ): ComponentFixture<ProfileAvatarComponent> {
    const authService = {
      user$: of(user),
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
    fixture.detectChanges();
    return fixture;
  }

  function openDropdown(fixture: ComponentFixture<ProfileAvatarComponent>) {
    TestBed.inject(LayoutServiceBase).showProfileDropdownSidebar();
    fixture.detectChanges();
  }

  const entryLabels = (fixture: ComponentFixture<ProfileAvatarComponent>) =>
    Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll('.hover-card'),
    ).map((entry) => entry.textContent!.trim());

  const largeAvatar = (fixture: ComponentFixture<ProfileAvatarComponent>) =>
    (fixture.nativeElement as HTMLElement).querySelector(
      'p-avatar[size="xlarge"]',
    ) as HTMLElement;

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
});
