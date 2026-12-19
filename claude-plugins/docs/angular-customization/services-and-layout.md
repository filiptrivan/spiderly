# Angular Customization: service overrides, layout and menu

## Service Overrides

### ConfigServiceBase

```typescript
@Injectable({ providedIn: "root" })
export class ConfigService extends ConfigServiceBase {
  override logoPath = "assets/images/my-logo.png";
  override companyName = "My Company";
  override primaryColor = "#3B82F6";
  override defaultPageSize = 25;
  override loginSlug = "sign-in";
  override showGoogleAuth = true;
}
```

Key properties: `apiUrl`, `frontendUrl`, `GoogleClientId`, `companyName`, `primaryColor`, `logoPath`, `defaultPageSize`, `loginSlug`, `showGoogleAuth`.

### AuthServiceBase

Override hooks for custom post-auth behavior. Each hook is an arrow-function property, so an
override replaces the base's own hook (there is no `super` call) and repeats the base's work:

- `onAfterLogout`: the base clears the permission codes and opens the login page. An override
  that skips this leaves a signed-out user on the page they were on.
- `onAfterRefreshToken`: the base loads the permission codes after every authenticated refresh,
  the page load's included. An override that skips this leaves the menu with no permission codes
  after a reload.

```typescript
export class AuthService extends AuthServiceBase {
  override onAfterLogout = () => {
    this.cacheService.clear();
    this._currentUserPermissionCodes.next(null); // the base's work
    this.router.navigate([this.config.loginSlug]); // the base's work
  };

  override onAfterRefreshToken = () => {
    this.analyticsService.trackSessionRefresh();
    this.setCurrentUserPermissionCodes().subscribe(); // the base's work
  };
}
```

Key observables: `user$` (current user), `currentUserPermissionCodes$` (permission codes).

### LayoutServiceBase

```typescript
export class LayoutService extends LayoutServiceBase {
  override initTopBarData = (): Observable<InitTopBarData> =>
    this.authService.user$.pipe(
      map(currentUser => new InitTopBarData({
        companyName: this.config.companyName,
        userProfilePath: `/users/${currentUser?.id}`,
        showProfileIcon: true,
        currentUser,
      }))
    );
}
```

`initTopBarData` is an arrow property, so an override is one too. The default `userProfilePath` is `/administration/users/<id>`. An app with no user details page leaves `userProfilePath` out: the profile dropdown then draws no "Your profile" entry, and the large avatar has no click.

#### Theme Configuration (AppConfig)

```typescript
layoutConfig: AppConfig = {
  inputStyle: "outlined", // 'outlined' | 'filled'
  colorScheme: "light", // 'light' | 'dark'
  menuMode: "static", // 'static' | 'overlay'
  scale: 14, // Font scale
  ripple: false,
  theme: "lara-light-indigo",
  color: "var(--p-primary-color)",
};
```

## Layout & Menu

### SpiderlyMenuItem

```typescript
interface SpiderlyMenuItem extends PrimeNG.MenuItem {
  hasPermission?: (permissionCodes: string[]) => boolean;
  showPartnerDialog?: boolean;
}
```

### Menu Setup

```typescript
// In layout.component.ts:
menu: SpiderlyMenuItem[] = [
  {
    label: this.translocoService.translate('Dashboard'),
    icon: 'pi pi-fw pi-home',
    routerLink: ['/dashboard'],
  },
  {
    label: this.translocoService.translate('Products'),
    icon: 'pi pi-fw pi-box',
    items: [
      { label: 'All Products', routerLink: ['/product-list'] },
      { label: 'Categories', routerLink: ['/category-list'] },
    ],
  },
];
```

### Layout Template

```html
<!-- Side menu (default) -->
<spiderly-layout [menu]="menu" [isSideMenuLayout]="true">
  <router-outlet></router-outlet>
</spiderly-layout>

<!-- Top menu -->
<spiderly-layout [menu]="menu" [isSideMenuLayout]="false">
  <router-outlet></router-outlet>
</spiderly-layout>
```

The side menu's desktop collapse state persists automatically (localStorage key `spiderly-layout:menu-desktop-inactive`), so the sidebar stays collapsed/expanded across reloads.
