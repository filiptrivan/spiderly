import { Component, EventEmitter, Output, ViewChild } from '@angular/core';
import { AutoComplete, AutoCompleteCompleteEvent } from 'primeng/autocomplete';
import { BaseDropdownControl } from './base-dropdown-control';

@Component({
  selector: 'base-autocomplete-control',
  template: '',
  styles: [],
  standalone: false,
})
export class BaseAutocompleteControl extends BaseDropdownControl {
  @Output() onTextInput: EventEmitter<AutoCompleteCompleteEvent> =
    new EventEmitter();
  @ViewChild(AutoComplete) autoComplete: AutoComplete;

  /**
   * A focus opens the list of options (`completeOnFocus`), and the open list would cover the error
   * message under the control. So this focus opens no list. A person's own focus still opens it.
   */
  override focusForFieldError(): void {
    // PrimeNG 19.1.3 completes on a focus only while `dirty` is false, and its blur sets it to false
    // again (AutoComplete.onInputFocus and onInputBlur, read 2026-12-05).
    if (this.autoComplete) this.autoComplete.dirty = true;
    super.focusForFieldError();
  }
}
