import {
  Component,
  DestroyRef,
  ElementRef,
  EventEmitter,
  inject,
  Input,
  Output,
  ViewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { NavigationEnd, Router, RouterModule } from '@angular/router';
import { AvatarModule } from 'primeng/avatar';
import { LayoutServiceBase } from '../../../services/app-layout.service.base';
import { UserBase } from '../../../entities/security-entities';
import { filter } from 'rxjs';
import { AuthServiceBase } from '../../../services/auth.service.base';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import { SpiderlyButtonComponent } from '../../spiderly-buttons/spiderly-button/spiderly-button.component';
import { ConfigServiceBase } from '../../../services/config.service.base';
import { provideSpiderlyScope } from '../../../i18n/spiderly-scope';

@Component({
  selector: 'spiderly-profile-avatar',
  templateUrl: './profile-avatar.component.html',
  providers: [provideSpiderlyScope()],
  styleUrl: './profile-avatar.component.scss',
  imports: [
    CommonModule,
    RouterModule,
    AvatarModule,
    SpiderlyButtonComponent,
    TranslocoDirective,
  ],
})
export class ProfileAvatarComponent {
  @Input() isSideMenuLayout = true;
  @Input() routeOnLargeProfileAvatarClick = true;
  /** Whether the login button is shown when no user is signed in. Defaults to `true`. */
  @Input() showLoginButton = true;
  @Input() routeToLoginPage = true;
  @Input() loginButtonOutlined = false;
  @Input() loginButtonSeverity:
    | 'success'
    | 'info'
    | 'warn'
    | 'danger'
    | 'help'
    | 'primary'
    | 'secondary'
    | 'contrast'
    | null
    | undefined = 'primary';
  @Input() loginButtonSize: 'small' | 'large' | undefined;
  @Output() onLoginButtonClick = new EventEmitter();
  @Input() menuItems: ProfileAvatarModalMenuItem[] = [];

  private readonly destroyRef = inject(DestroyRef);

  currentUser: UserBase;
  userProfilePath: string;
  avatarLabel: string;
  showProfileIcon = false;
  private defaultMenuItems: ProfileAvatarModalMenuItem[] = [];

  @ViewChild('topbarmenu') menu!: ElementRef;

  @ViewChild('topbarprofiledropdownmenubutton')
  topbarProfileDropdownMenuButton!: ElementRef;

  constructor(
    public layoutService: LayoutServiceBase,
    private authService: AuthServiceBase,
    protected router: Router,
    private translocoService: TranslocoService,
    public config: ConfigServiceBase,
  ) {}

  async ngOnInit() {
    this.defaultMenuItems = this.buildDefaultMenuItems();

    this.router.events
      .pipe(
        filter((event) => event instanceof NavigationEnd),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(() => {
        this.layoutService.state.profileDropdownSidebarVisible = false;
      });

    this.onAfterNgOnInit();
  }

  onAfterNgOnInit = () => {
    this.layoutService
      .initTopBarData()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((initTopBarData) => {
        this.userProfilePath = initTopBarData.userProfilePath;
        this.defaultMenuItems = this.buildDefaultMenuItems();
        this.showProfileIcon = initTopBarData.showProfileIcon;
        this.currentUser = initTopBarData.currentUser;
        this.avatarLabel = initTopBarData.currentUser?.email
          ?.charAt(0)
          .toLocaleUpperCase();
      });
  };

  /** The app's own `menuItems`, else the default entries. */
  get shownMenuItems(): ProfileAvatarModalMenuItem[] {
    return this.menuItems.length > 0 ? this.menuItems : this.defaultMenuItems;
  }

  get routesOnLargeProfileAvatarClick(): boolean {
    return this.routeOnLargeProfileAvatarClick && this.hasUserProfilePage;
  }

  /**
   * An empty or absent `userProfilePath` from `initTopBarData` means the app has no user details
   * page: the dropdown draws no "Your profile" entry, and the large avatar has no click.
   */
  private get hasUserProfilePage(): boolean {
    return !!this.userProfilePath;
  }

  private buildDefaultMenuItems(): ProfileAvatarModalMenuItem[] {
    const profileItems: ProfileAvatarModalMenuItem[] = this.hasUserProfilePage
      ? [
          {
            label: this.translocoService.translate('spiderly.YourProfile'),
            icon: 'pi-user',
            showSeparator: true,
            onClick: () => {
              this.openUserProfilePage();
            },
          },
        ]
      : [];

    return [
      ...profileItems,
      {
        label: this.translocoService.translate('spiderly.Logout'),
        icon: 'pi-sign-out',
        showSeparator: true,
        onClick: () => {
          this.authService.logout();
        },
      },
    ];
  }

  onDocumentClick(event: any) {
    if (!this.menu.nativeElement.contains(event.target)) {
      if (this.layoutService.state.profileDropdownSidebarVisible == true) {
        this.layoutService.state.profileDropdownSidebarVisible = false;
      }
    }
  }

  routeToUserPage() {
    if (this.routesOnLargeProfileAvatarClick) {
      this.openUserProfilePage();
    }
  }

  private openUserProfilePage() {
    this.router.navigateByUrl(this.userProfilePath);
  }

  loginButtonClick() {
    if (this.routeToLoginPage) {
      this.router.navigateByUrl(this.config.loginSlug);
    }

    this.onLoginButtonClick.next(null);
  }
}

export interface ProfileAvatarModalMenuItem {
  label?: string;
  icon?: string;
  showSeparator?: boolean;
  onClick?: () => void;
}
