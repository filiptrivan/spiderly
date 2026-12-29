# Angular Customization: data table

## Data Table

Filtering (the filter store, chip bar and views) and the column chooser: [data-table-state.md](data-table-state.md).

### Lazy Load Mode (server-side pagination, default)

```html
<spiderly-data-table
  [cols]="cols"
  [getPaginatedListObservableMethod]="getPaginatedProductListMethod"
  [additionalFilterIdLong]="categoryId"
  [navigateOnRowClick]="true"
  [rowNavigationPath]="'/product-list'"
>
</spiderly-data-table>
```

Lazy tables are always deterministically ordered: when no sort is active the backend falls back to `Id` DESC (newest first). Declare `defaultSortField` (+ `defaultSortOrder`) when a page wants a different, user-visible default — it renders as a normal header sort arrow, persisted user sort wins over it, and un-sorting (tri-state header click, the sort picker's reset row) returns to it instead of "unsorted". Clear filters never touches the sort — sort has its own affordances.

Every paginated table offers a rows-per-page dropdown — `rowsPerPageOptions`, default `[10, 25, 50, 100]`; a custom initial `rows` value is merged in automatically. The user's pick rides PrimeNG table state, so it persists per table under the existing `stateKey` (session-scoped unless `stateStorage: 'local'`).

### Client-Side Mode

```html
<spiderly-data-table [cols]="cols" [items]="localItems" [hasLazyLoad]="false">
</spiderly-data-table>
```

### Column Definition

```typescript
cols: Column<ProductDTO>[] = [
  new Column({ field: 'title', name: 'Title', filterType: 'text', lockVisible: true }),
  new Column({ field: 'price', name: 'Price', filterType: 'numeric', decimalPlaces: 2 }),
  new Column({ field: 'createdAt', name: 'Created', filterType: 'date', showTime: true, visible: false }),
  new Column({ field: 'isActive', name: 'Active', filterType: 'boolean' }),
  new Column({ field: 'categoryDisplayName', name: 'Category', filterType: 'multiselect',
    dropdownOrMultiselectValues: this.categoryOptions }),
  new Column({
    actions: [
      new Action({ field: 'Details', icon: 'pi pi-pencil' }),
      new Action({ field: 'Delete' }),
      new Action({ field: 'custom', name: 'Clone', icon: 'pi pi-copy', onClick: (e) => this.clone(e.id) }),
    ]
  }),
];
```

A `boolean` column shows `true` as "Yes", and `false` and null as "No", since a checkbox's null means false. A `bool?` whose null means "not set" (inherit, unknown) declares `triState: true`, and its null shows as an empty cell.

Headers are click-to-sort by default; disable with `sortable: false`. Columns whose `field` ends in `CommaSeparated` are auto-disabled — the backend generates no sort case for collection columns and rejects unknown sort fields with a 400, so the table never offers the click.

The table lays its columns out from their **declared widths, never from the rows on screen** (`table-layout: fixed`). The browser default would size every column from the content of the page currently rendered, so a column is one width on this page and another on the next, and a filter — which narrows the variety of values in the column it filters — shifts the whole grid under an operator who is scanning it.

Widths default per `filterType` (the column's value shape) and are generous, so a column of short values (an amount, a status code) may reserve more than it uses. `width: '8rem'` overrides the default for one column.

Declared widths behave as **ratios**, not caps: the table shares its surplus in proportion to them, so a column carrying long values wants the larger number. A table whose columns need more room than its container gets is widened to their sum and scrolls horizontally, rather than crushing the columns.

Because a column no longer widens to fit its text, long values wrap and would grow the row instead. The default cell clamps to one line with an ellipsis. **A column rendering its own `spiderlyCellTemplate` clamps its own lines** — the library's rule cannot reach markup that carries the consumer's style encapsulation. Write the clamp against the cell custom properties, with your clamp as the fallback:

```scss
.my-cell-line {
  overflow: var(--spiderly-cell-overflow, hidden);
  text-overflow: ellipsis;
  white-space: var(--spiderly-cell-white-space, nowrap);
}
```

The table sets those two properties on a cell whose column the operator wrapped from the header menu ("wrap text"), and they inherit into projected markup — so a clamp written this way follows the toggle for free, while a hard-coded `white-space: nowrap` turns the menu item into a silent no-op for your column. (`text-overflow` stays literal: it has no effect once `overflow` is `visible`, so the contract doesn't carry it.) Two traps when you write that rule: a flex item needs `min-width: 0` (its default `min-width: auto` floors it at the content width and the ellipsis never fires), and any pill or badge sitting beside the text needs `flex: none` so the text is what gives way.

### Custom Cell Content (per-column templates)

Project an `<ng-template spiderlyCellTemplate="field">` to render one column's cells yourself instead of the plain formatted value. Import `SpiderlyCellTemplateDirective` in the consuming component. Columns with no matching template keep the built-in rendering, so a table opts in one column at a time.

```html
<spiderly-data-table [cols]="cols" [getPaginatedListObservableMethod]="getListMethod">
  <ng-template spiderlyCellTemplate="orderNumber" let-row let-displayValue="displayValue">
    <a [routerLink]="['/orders', row.id]">{{ displayValue }}</a>
    <div class="secondary">{{ row.itemCount }} items</div>
  </ng-template>
</spiderly-data-table>
```

- Context: `let-row` (`$implicit`, the full row), `let-value="value"` (raw), `let-displayValue="displayValue"` (**what the table would have rendered** — formatted for the column's `filterType` and the app's `LOCALE_ID`, so a template that only decorates the value never re-implements that), `let-col="col"`. `value` / `displayValue` mean the same here as on `CellClickEvent`, so a column carrying both a click handler and a template reads one vocabulary.
- **Cells only.** The header and its sorting are untouched, and the column's filter (a store entry, see Filtering in [data-table-state.md](data-table-state.md)) works whatever the template draws.
- The template binds to the **consuming component**, so its handlers and pipes are yours.
- A real `<a [routerLink]>` here beats `onCellClick` for navigation — middle-click and Ctrl+click open a new tab, which a JavaScript `navigate()` does not.
- A `multiselect` column needs no template for readable cells — `getRowData` already maps the stored value through the column's `dropdownOrMultiselectValues` (raw value as the fallback while options load). Reach for a template only when the row carries a better display value than the option list can give (e.g. a `*DisplayName` the DTO already holds).

### Custom Toolbar Actions

Project an `<ng-template spiderlyDataTableActions>` to add your own buttons (or any markup) to the table's toolbar, alongside the built-in Columns / Export to Excel / Reload / Delete Selected buttons. Import `SpiderlyDataTableActionsDirective` in the consuming component.

```html
<spiderly-data-table [cols]="cols" [getPaginatedListObservableMethod]="getListMethod">
  <ng-template spiderlyDataTableActions>
    <button pButton class="p-button-outlined" style="flex: none"
            icon="pi pi-check" [label]="t('ApproveAll')" (click)="approveAll()"></button>
  </ng-template>
</spiderly-data-table>
```

- The projected content renders **ahead of** the built-in buttons, so its position stays stable even as the conditional Delete Selected button appears/disappears.
- The template binds to the **consuming component** (`(click)` calls your method), and root-level buttons inherit the toolbar's spacing + responsive stacking.
- No table state is passed as context — read it from the table's outputs (`onLazyLoad` for the current `Filter`, `onTotalRecordsChange`, `onRowSelect`) when an action needs it.

### Content Between the Filters and the Rows

Project an `<ng-template spiderlyDataTableBelowFilters>` to put your own content between the filter bar and the table's rows, above the column headers. Import `SpiderlyDataTableBelowFiltersDirective` in the consuming component. A table without the template renders nothing there.

```html
<spiderly-data-table [cols]="cols" [filters]="filters" [getPaginatedListObservableMethod]="getListMethod">
  <ng-template spiderlyDataTableBelowFilters>
    <p *ngIf="notice" style="margin: 8px 0 0">{{ notice }}</p>
  </ng-template>
</spiderly-data-table>
```

- A block element at the template's root takes the full width. The table adds no wrapper and no spacing: set your own margin, and a template that renders nothing leaves no gap.
- The template binds to the **consuming component** and gets no context, as the toolbar actions do.
- A table with no `[filters]` renders the content in the same place, under the toolbar.

### Row selection (checkbox column + shift-click ranges)

`selectionMode: 'multiple'` renders a checkbox column (auto-enabled when `deleteListFromTableObservableMethod` is set). On a `navigateOnRowClick` table, no interactive cell doubles as navigation: the checkbox column, action icons, editable cells and `onCellClick` cells all keep their click to themselves. Row navigation resolves the id through `idField`.

**Shift+click selects a range**: click one checkbox, hold Shift, click another — every row between receives the *clicked checkbox's new state* (shift-checking selects the range, shift-unchecking clears it). The anchor is the last clicked checkbox, and a range only ever spans rows visible on the current page: if the anchor is no longer among them, the shift-click degrades to a plain toggle. (A client-side sort that keeps both rows on screen ranges over the *new* visual order, which is what the user sees and expects.) Rows already in the target state are skipped; each actual change emits `onRowSelect`/`onRowUnselect` exactly as a single click would, so delta-based consumers (`newlySelectedItems`/`unselectedItems`) need no changes.

### Paging scrolls the list back into view

Changing the page or the page size scrolls the table's wrapper back under the top of the viewport, so the new rows are what you land on rather than the paginator you just clicked. It is instant, never animated, and it does nothing when the table's top is already visible — a table placed below other content on a details page will not push that content off-screen.

The amount of fixed chrome to clear comes from the `--spiderly-viewport-top-inset` CSS variable, which `spiderly`'s own layout declares on `html` (defaulting to `--spiderly-topbar-height`). If you run your own fixed header, or pin a second bar below spiderly's topbar, declare the inset to match:

```css
html {
  --spiderly-viewport-top-inset: 8rem;
}
```

Set the inset rather than stretching `--spiderly-topbar-height`, which is the topbar's actual height. Leave it undeclared and the table scrolls to the true top of the viewport, which is correct when nothing is pinned there.

### Key Inputs

| Input                              | Type                     | Default | Purpose                 |
| ---------------------------------- | ------------------------ | ------- | ----------------------- |
| `cols`                             | `Column[]`               | —       | Column definitions      |
| `filters`                          | `FilterSource`           | —       | The page's filter store (see Filtering); read once at init |
| `views`                            | `TableView[]`            | —       | Saved questions rendered as tabs above the bar, each with an optional `count` badge and declared `columns` |
| `getPaginatedListObservableMethod` | `(filter) => Observable` | —       | Server-side data source |
| `additionalFilterIdLong`           | `number`                 | —       | Parent entity filter    |
| `hasLazyLoad`                      | `boolean`                | `true`  | Server vs client mode   |
| `items`                            | `any[]`                  | —       | Client-side data        |
| `selectionMode`                    | `'single' \| 'multiple'` | —       | Selection mode          |
| `rows`                             | `number`                 | `10`    | Initial page size       |
| `rowsPerPageOptions`               | `number[]`               | `[10, 25, 50, 100]` | Paginator page-size choices |
| `navigateOnRowClick`               | `boolean`                | `false` | Click row → details     |
| `rowNavigationPath`                | `string`                 | —       | Base path for row click |
| `defaultSortField`                 | `string`                 | —       | Sort applied while the user has none |
| `defaultSortOrder`                 | `1 \| -1`                | `1`     | Direction for `defaultSortField` |
| `showAddButton`                    | `boolean`                | `true`  | Show "New" button       |
| `showExportToExcelButton`          | `boolean`                | `true`  | Show Excel export       |
| `readonly`                         | `boolean`                | `false` | Disable mutations       |

### Key Outputs

| Output                  | Payload         | Purpose               |
| ----------------------- | --------------- | --------------------- |
| `onRowSelect`           | `RowClickEvent` | Row selected          |
| `onRowUnselect`         | `RowClickEvent` | Row deselected        |
| `onIsAllSelectedChange` | `AllClickEvent` | Select-all toggled    |
| `onTotalRecordsChange`  | `number`        | Total records updated |
