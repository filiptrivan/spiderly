import { Checkbox } from 'primeng/checkbox';
import { DatePicker } from 'primeng/datepicker';
import { MultiSelect } from 'primeng/multiselect';
import { Select } from 'primeng/select';

import { MatchModeCodes } from '../enums/match-mode-enum-codes';
import { booleanFilter, dateFilter, numberFilter } from './filter-definitions';
import { createFilterStore } from './filter-store';
import {
  renderBar,
  editor,
  control,
  startEditing,
  typeAndApply,
  chips,
} from './spiderly-filter-bar.fixtures.spec';

// The editor, opened from the bar's add menu.
describe('SpiderlyFilterBarComponent', () => {
  // Every DOM control hands back a string. Storing it as one puts `"5"` in a numeric constraint,
  // which the paginator compares against an integer column — so the coercion belongs here, at the
  // one place the control's raw value enters the store.
  it('coerces the number control back to a number', async () => {
    const filters = createFilterStore({
      orderStatusId: numberFilter({ label: 'Status' }),
    });

    const fixture = renderBar(filters);
    await startEditing(fixture);
    typeAndApply(fixture, '5');

    expect(filters.toFilterPayload()).toEqual({
      orderStatusId: [{ matchMode: MatchModeCodes.Equals, value: 5 }],
    });
  });

  // An emptied number box hands back "", and Number("") is 0. Coercing naively would apply a
  // filter for zero and draw a chip reading "0" over a control the operator had just cleared.
  it('treats an emptied number control as blank, not as zero', async () => {
    const filters = createFilterStore({
      orderStatusId: numberFilter({ label: 'Status' }),
    });

    const fixture = renderBar(filters);
    await startEditing(fixture);
    typeAndApply(fixture, '');

    expect(filters.applied()).toEqual([]);
    expect(filters.toFilterPayload()).toEqual({});
  });

  // `false` is a FILTER ("show me the ones that are not company orders"), not an empty control.
  // Every naive blank check treats it as nothing, which is why it gets its own test rather than
  // riding along with the `true` case.
  it('applies a boolean control, and false narrows rather than clearing', async () => {
    const filters = createFilterStore({
      isCompanyOrder: booleanFilter({ label: 'Firma' }),
    });

    const fixture = renderBar(filters);
    await startEditing(fixture);

    control(fixture, Checkbox).onChange.emit({
      originalEvent: new Event('change'),
      checked: false,
    });
    fixture.detectChanges();

    editor(fixture)
      .querySelector<HTMLButtonElement>('[data-testid="filter-editor-apply"]')!
      .click();
    fixture.detectChanges();

    expect(filters.toFilterPayload()).toEqual({
      isCompanyOrder: [{ matchMode: MatchModeCodes.Equals, value: false }],
    });
    // And the chip says so in words: String(false) would put "false" in front of an operator.
    expect(chips(fixture)[0].textContent).toContain('No');
  });

  // Two things at once, because they only fail together: the direction has to be pickable (a date
  // filter is useless if it can only ever mean "after"), and the control's "2026-09-01" has to
  // become the LOCAL midnight a person means. new Date("2026-09-01") parses as UTC, which in
  // Belgrade is 02:00 on the 1st — two hours of rows on the wrong side of "before".
  it('applies a date in the chosen direction, at local midnight', async () => {
    const filters = createFilterStore({
      createdAt: dateFilter({ label: 'Datum' }),
    });

    const fixture = renderBar(filters);
    await startEditing(fixture);

    control(fixture, Select).onChange.emit({
      originalEvent: new Event('change'),
      value: MatchModeCodes.LessThan,
    });
    fixture.detectChanges();

    control(fixture, DatePicker).selectDate({ year: 2026, month: 8, day: 1 });
    fixture.detectChanges();

    editor(fixture)
      .querySelector<HTMLButtonElement>('[data-testid="filter-editor-apply"]')!
      .click();
    fixture.detectChanges();

    expect(filters.toFilterPayload()).toEqual({
      createdAt: [
        { matchMode: MatchModeCodes.LessThan, value: new Date(2026, 8, 1) },
      ],
    });
  });

  it('applies a date typed into the datepicker', async () => {
    const filters = createFilterStore({
      createdAt: dateFilter({ label: 'Datum' }),
    });
    const fixture = renderBar(filters);
    await startEditing(fixture);

    const input = editor(fixture).querySelector<HTMLInputElement>(
      'p-datepicker input',
    )!;
    for (const key of '09/01/2026') {
      input.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true }));
      input.value += key;
      input.dispatchEvent(new Event('input', { bubbles: true }));
      fixture.detectChanges();
    }

    const date = new Date(2026, 8, 1);
    expect(control(fixture, DatePicker).value).toEqual(date);
    expect(filters.toFilterPayload()).toEqual({});

    editor(fixture)
      .querySelector<HTMLButtonElement>('[data-testid="filter-editor-apply"]')!
      .click();
    fixture.detectChanges();

    expect(filters.toFilterPayload()).toEqual({
      createdAt: [{ matchMode: MatchModeCodes.GreaterThan, value: date }],
    });
    expect(chips(fixture).length).toBe(1);
  });

  // The only path by which orderStatusId can exist: "Processing OR PreparingForShipping" is the
  // question asked before every bulk action, and only `In` expresses it. Declaring options is what
  // asks for it — the same rule as the table's [filters], where the shape of the input is the
  // switch rather than a mode flag.
  it('sends In over the ticked options when a filter declares them', async () => {
    const filters = createFilterStore({
      orderStatusId: numberFilter({
        label: 'Status',
        options: [
          { value: 2, label: 'U pripremi' },
          { value: 3, label: 'Spremna' },
        ],
      }),
    });

    const fixture = renderBar(filters);
    await startEditing(fixture);

    const picker = control(fixture, MultiSelect);
    expect(picker.options!.length).toBe(2);

    picker.onChange.emit({ originalEvent: new Event('change'), value: [2, 3] });
    fixture.detectChanges();

    editor(fixture)
      .querySelector<HTMLButtonElement>('[data-testid="filter-editor-apply"]')!
      .click();
    fixture.detectChanges();

    expect(filters.toFilterPayload()).toEqual({
      orderStatusId: [{ matchMode: MatchModeCodes.In, value: [2, 3] }],
    });
  });

  // `In` needs a list of values, and the editor only draws one when the filter declares options.
  // Offering it on a plain number filter hands the operator a mode with no control behind it.
  it('does not offer In on a number filter that declares no options', async () => {
    const filters = createFilterStore({
      total: numberFilter({ label: 'Iznos' }),
    });

    const fixture = renderBar(filters);
    await startEditing(fixture);

    const offered = (
      control(fixture, Select).options as { value: MatchModeCodes }[]
    ).map((option) => option.value);

    // Display order comes from the one operator table (`allowed-operators.ts`) — the order the
    // legacy header dropdowns always shipped.
    expect(offered).toEqual([
      MatchModeCodes.Equals,
      MatchModeCodes.LessThan,
      MatchModeCodes.GreaterThan,
    ]);
  });
});
