import { Component, EventEmitter, Input, Output } from '@angular/core';
import { CommonModule } from '@angular/common';
import { ButtonModule } from 'primeng/button';
import { SplitButtonModule } from 'primeng/splitbutton';
import { Subject, Subscription, throttleTime } from 'rxjs';
import { Router } from '@angular/router';

@Component({
  selector: 'spiderly-button-base',
  template: ``,
  styles: [],
  imports: [CommonModule, ButtonModule, SplitButtonModule],
})
export class SpiderlyButtonBaseComponent {
  @Input() icon: string;
  /** Optional image icon (URL) rendered before the label — for brand logos (e.g. Google) that aren't PrimeNG font icons. */
  @Input() iconUrl: string;
  @Input() label: string;
  /** The button's accessible name. Give it to a button with only an icon, so a screen reader can name it. */
  @Input() ariaLabel: string;
  @Input() outlined: boolean = false;
  @Input() rounded: boolean = false;
  @Input() styleClass: string;
  @Input() routerLink: string;
  @Input() style: { [klass: string]: any };
  @Input() class: string;
  @Input() severity:
    | 'success'
    | 'info'
    | 'warn'
    | 'danger'
    | 'help'
    | 'primary'
    | 'secondary'
    | 'contrast'
    | null
    | undefined;
  @Input() size: 'small' | 'large' | undefined;
  @Input() disabled: boolean = false;

  @Output() onClick = new EventEmitter<Event>();
  private clickSubject = new Subject<Event>(); // Internal subject to handle click events.
  private subscription: Subscription;

  constructor(private router: Router) {}

  ngOnInit() {
    this.subscription = this.clickSubject
      .pipe(throttleTime(500))
      .subscribe((event: Event) => this.onClick.emit(event));
  }

  handleClick = (event: Event) => {
    event.preventDefault();
    event.stopPropagation();
    if (this.routerLink !== undefined) {
      this.router.navigate([this.routerLink]);
    } else {
      this.clickSubject.next(event);
    }
  };

  ngOnDestroy() {
    this.subscription.unsubscribe();
  }
}
