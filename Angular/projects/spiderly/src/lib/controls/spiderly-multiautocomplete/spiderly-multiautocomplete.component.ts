import { AfterViewChecked, Component, OnInit } from '@angular/core';
import {
  AutoCompleteCompleteEvent,
  AutoCompleteModule,
} from 'primeng/autocomplete';
import { BaseAutocompleteControl } from '../base-autocomplete-control';
import { CommonModule } from '@angular/common';
import { ReactiveFormsModule, FormsModule } from '@angular/forms';
import { RequiredComponent } from '../../components/required/required.component';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';

@Component({
  selector: 'spiderly-multiautocomplete',
  templateUrl: './spiderly-multiautocomplete.component.html',
  imports: [
    ReactiveFormsModule,
    FormsModule,
    AutoCompleteModule,
    CommonModule,
    RequiredComponent,
    TranslocoDirective,
  ],
})
export class SpiderlyMultiAutocompleteComponent
  extends BaseAutocompleteControl
  implements OnInit, AfterViewChecked
{
  constructor(protected override translocoService: TranslocoService) {
    super(translocoService);
  }

  override ngOnInit() {
    super.ngOnInit();
  }

  /**
   * PrimeNG draws the chosen values as a listbox with no name, and puts the input inside one of its
   * options, with no input to change either (PrimeNG 19). It draws an item for each value chosen
   * later, so this runs after each check.
   */
  ngAfterViewChecked() {
    const list = this.element.querySelector('.p-autocomplete-input-multiple');
    if (!list) return;
    list.setAttribute('role', 'group');
    if (this.getTranslatedLabel()) list.setAttribute('aria-labelledby', this.labelId);
    else list.removeAttribute('aria-labelledby');
    list.removeAttribute('aria-orientation');
    list.querySelector('.p-autocomplete-input-chip')?.setAttribute('role', 'none');
    for (const item of Array.from(list.querySelectorAll('.p-autocomplete-chip-item'))) {
      item.setAttribute('role', 'group');
      for (const name of ['aria-selected', 'aria-setsize', 'aria-posinset']) item.removeAttribute(name);
    }
  }

  search(event: AutoCompleteCompleteEvent) {
    this.onTextInput.next(event);
  }
}
