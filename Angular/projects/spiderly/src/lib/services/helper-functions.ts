import { HttpResponse } from '@angular/common/http';
import * as FileSaver from 'file-saver';
import mime from 'mime';
import 'reflect-metadata';
import { map, Observable } from 'rxjs';
import {
  Action,
  Column,
} from '../components/spiderly-data-table/spiderly-data-table.component';
import { SpiderlyTab } from '../components/spiderly-panels/panel-header/panel-header.component';
import { Codebook } from '../entities/codebook';
import { Filter } from '../entities/filter';
import { Namebook } from '../entities/namebook';
import { FilterOption } from '../filters/filter-definitions';
import { PrimengOption } from '../entities/primeng-option';

// Helper function for PrecisionScale validation (to be added in the TypeScript output):
export function validatePrecisionScale(
  value: any,
  precision: number,
  scale: number,
  ignoreTrailingZeros: boolean,
): boolean {
  if (typeof value !== 'number') return false;
  const [integerPart, decimalPart] = value.toString().split('.');
  if (integerPart.length > precision - scale) return false;
  if (decimalPart && decimalPart.length > scale) return false;
  if (
    !ignoreTrailingZeros &&
    decimalPart &&
    decimalPart.replace(/0+$/, '').length > scale
  )
    return false;
  return true;
}

export function getMimeTypeForFileName(fileName: string): string {
  return mime.getType(fileName) ?? 'application/octet-stream';
}

export function adjustColor(color: string, percent: number): string {
  if (!/^#([0-9A-F]{3}){1,2}$/i.test(color)) {
    console.error('Invalid hex color format');
  }

  let r: number, g: number, b: number;
  if (color.length === 7) {
    r = parseInt(color.slice(1, 3), 16);
    g = parseInt(color.slice(3, 5), 16);
    b = parseInt(color.slice(5, 7), 16);
  } else {
    r = parseInt(color[1] + color[1], 16);
    g = parseInt(color[2] + color[2], 16);
    b = parseInt(color[3] + color[3], 16);
  }

  const adjust = (value: number, percent: number): number => {
    const amount = (percent / 100) * 255;
    const newValue = Math.min(Math.max(value + amount, 0), 255);
    return Math.round(newValue);
  };

  r = adjust(r, percent);
  g = adjust(g, percent);
  b = adjust(b, percent);

  const toHex = (value: number): string => {
    const hex = value.toString(16).padStart(2, '0');
    return hex;
  };

  return `#${toHex(r)}${toHex(g)}${toHex(b)}`;
}

// new Date('yyyy-MM-dd') is parsed as UTC midnight per the JS spec, which shifts to the previous day
// in negative-UTC locales. Construct via numeric components to anchor at local midnight instead.
export function parseDateOnlyLocal(s: string): Date | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(s);
  if (!m) return null;
  return new Date(+m[1], +m[2] - 1, +m[3]);
}

export function getHtmlImgDisplayString64(base64String: string) {
  if (base64String == null) return null;

  const [header, base64Content] = base64String.split(';base64,');
  const fileName = header.split('=')[1];
  const mimeType = getMimeTypeForFileName(fileName);
  return `data:${mimeType};base64, ${base64Content}`;
}

export function nameof<TObject>(obj: TObject, key: keyof TObject): string;
export function nameof<TObject>(key: keyof TObject): string;
export function nameof(key1: any, key2?: any): any {
  return key2 ?? key1;
}
export function nameOf<TObject extends { name: S }, S extends string>(
  funcOrClass: TObject,
): S {
  return funcOrClass.name;
}

export function getParentUrl(currentUrl: string) {
  const urlSegments = currentUrl.split('/');
  urlSegments.pop();
  const parentUrl = urlSegments.join('/');
  return parentUrl;
}

// export function getMonth(number: number): string {
//   const months: string[] = [
//     "January", "February", "March", "April", "May", "June",
//     "July", "August", "September", "October", "November", "December"
//   ];

//   if (number < 1 || number > 12) {
//     throw new Error("Invalid month number. It should be between 1 and 12.");
//   }

//   return months[number - 1];
// }

export function getMonth(numberOfTheMonth: number): string {
  const meseci: string[] = [
    'Januar',
    'Februar',
    'Mart',
    'April',
    'Maj',
    'Jun',
    'Jul',
    'Avgust',
    'Septembar',
    'Oktobar',
    'Novembar',
    'Decembar',
  ];

  if (numberOfTheMonth < 1 || numberOfTheMonth > 12) {
    console.error('Nevažeći broj meseca. Broj treba biti između 1 i 12.');
  }

  return meseci[numberOfTheMonth - 1];
}

export function singleOrDefault<T>(
  array: T[],
  predicate: (item: T) => boolean,
): T | undefined {
  const filtered = array.filter(predicate);
  if (filtered.length > 1) {
    throw new Error('Sequence contains more than one matching element.');
  }
  return filtered[0];
}

export function pushAction(cols: Column[], action: Action) {
  const actionsColumn = singleOrDefault(cols, (x) => x.actions != null);
  if (actionsColumn) {
    actionsColumn.actions = [...actionsColumn.actions, action];
  }
}

export function deleteAction(cols: Column[], actionField: string): void {
  const actionsColumn = singleOrDefault(cols, (x) => x.actions != null);

  if (actionsColumn && actionsColumn.actions) {
    const index = actionsColumn.actions.findIndex(
      (a) => a.field === actionField,
    );
    if (index !== -1) {
      actionsColumn.actions.splice(index, 1);
    }
  }
}

export function getFileNameFromContentDisposition(
  resp: HttpResponse<Blob>,
  defaultName: string,
): string {
  let fileName;
  if (resp && resp.headers && resp.headers.get('Content-Disposition')) {
    let val = resp.headers.get('Content-Disposition');
    let start = val.indexOf('filename=');
    if (start != -1) {
      let end = val.indexOf(';', start);
      fileName =
        end != -1 ? val.substring(start + 9, end) : val.substring(start + 9);
      fileName = fileName.split('"').join('');
    }
  }
  return fileName ?? defaultName;
}

export function toCommaSeparatedString<T>(input: T[]): string {
  const stringList = input.map((item) => item?.toString() ?? '');

  if (stringList.length > 1) {
    return `${stringList.slice(0, -1).join(', ')} and ${stringList[stringList.length - 1]}`;
  } else {
    return stringList[0] ?? '';
  }
}

export function isFileImageType(mimeType: string): boolean {
  if (mimeType.startsWith('image/')) {
    return true;
  }

  return false;
}

export function isExcelFileType(mimeType: string): boolean {
  if (
    mimeType ===
      'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' ||
    mimeType === 'application/vnd.ms-excel'
  ) {
    return true;
  }

  return false;
}

export function saveResponseAsFile(
  res: HttpResponse<Blob>,
  fallbackName: string,
): void {
  if (res?.body == null) {
    return;
  }
  let fileName = getFileNameFromContentDisposition(res, fallbackName);
  FileSaver.saveAs(res.body, decodeURIComponent(fileName));
}

export function exportListToExcel(
  exportListToExcelObservableMethod: (filter: Filter) => Observable<any>,
  filter: Filter,
) {
  exportListToExcelObservableMethod(filter).subscribe((res) => {
    saveResponseAsFile(res, 'ExcelExport.xlsx');
  });
}

export function getPrimengNamebookOptions(
  namebookList: Namebook[],
): PrimengOption[] {
  return namebookList.map((x) => ({ label: x.displayName, code: x.id }));
}

/**
 * The filter store's twin of `getPrimengNamebookOptions` — same namebook in, the store's
 * `{ value, label }` shape out (a `FilterOption` is not a `PrimengOption`: that one's `code` is
 * deliberate, see `primeng-option.ts`). Every consumer filling a pick-list filter from a lookup
 * needs this map; without it each page re-derives the three lines.
 */
export function getFilterOptions(namebookList: Namebook[]): FilterOption[] {
  return namebookList.map((x) => ({ value: x.id, label: x.displayName }));
}

export function getPrimengDropdownNamebookOptions(
  getDropdownListObservable: (
    parentEntityId?: number,
  ) => Observable<Namebook[]>,
  parentEntityId?: number,
): Observable<PrimengOption[]> {
  return getDropdownListObservable(parentEntityId ?? 0).pipe(
    map((res) => getPrimengNamebookOptions(res)),
  );
}

export function getPrimengDropdownCodebookOptions(
  getDropdownListObservable: () => Observable<Codebook[]>,
): Observable<PrimengOption[]> {
  return getDropdownListObservable().pipe(
    map((res) => {
      return res.map((x) => ({ label: x.displayName, code: x.code }));
    }),
  );
}

export function getPrimengAutocompleteNamebookOptions(
  getAutocompleteListObservable: (
    limit: number,
    query: string,
    parentEntityId?: number,
  ) => Observable<Namebook[]>,
  limit: number,
  query: string,
  parentEntityId?: number,
): Observable<PrimengOption[]> {
  return getAutocompleteListObservable(limit, query, parentEntityId ?? 0).pipe(
    map((res) => {
      return res.map((x) => ({ label: x.displayName, code: x.id }));
    }),
  );
}

export function getPrimengAutocompleteCodebookOptions(
  getAutocompleteListObservable: (
    limit: number,
    query: string,
  ) => Observable<Codebook[]>,
  limit: number,
  query: string,
): Observable<PrimengOption[]> {
  return getAutocompleteListObservable(limit, query).pipe(
    map((res) => {
      return res.map((x) => ({ label: x.displayName, code: x.code }));
    }),
  );
}

export const isNullOrEmpty = (input: string) => {
  if (input == null || input === '') {
    return true;
  }

  return false;
};

export const selectedTab = (tabs: SpiderlyTab[]): number => {
  const tab = singleOrDefault(tabs, (x) => x.isSelected);

  if (tab) {
    return tab.id;
  } else {
    return null;
  }
};

export function firstCharToUpper(input: string): string {
  return input.charAt(0).toUpperCase() + input.slice(1);
}

export function splitPascalCase(input: string) {
  const regex = /($[a-z])|[A-Z][^A-Z]+/g;
  return input.match(regex).join(' ');
}

export function capitalizeFirstChar(str: string): string {
  if (!str) return str;
  return str.charAt(0).toUpperCase() + str.slice(1);
}

export function kebabToTitleCase(input: string): string {
  return input
    .split('-')
    .map((word) => word.charAt(0).toUpperCase() + word.slice(1))
    .join(' ');
}

export const PROPS_KEY = Symbol('props');

export function ReflectProp(target: any, propertyKey: string) {
  const props = Reflect.getMetadata(PROPS_KEY, target) || [];
  Reflect.defineMetadata(PROPS_KEY, [...props, propertyKey], target);
}

/** `width` and `height` are both absent for a picture the browser cannot decode (a TIFF in Chrome). */
export function getImageDimensions(
  file: File,
): Promise<{ width?: number; height?: number }> {
  return new Promise((resolve) => {
    const img = new Image();
    img.onload = () => {
      resolve({ width: img.width, height: img.height });
      URL.revokeObjectURL(img.src);
    };
    img.onerror = () => {
      resolve({ width: undefined, height: undefined });
      URL.revokeObjectURL(img.src);
    };
    img.src = URL.createObjectURL(file);
  });
}

/**
 * Scrolls `element` back under the top of the viewport, but only when it has already scrolled
 * above it. Set the element's `scroll-margin-top` to whatever fixed chrome must stay clear.
 * Assumes the element's nearest scroll container is the viewport itself.
 */
// This is the one full telling of the decisions below; paging is the caller (the data table's
// and the data view's `onPageChange()`).
// - The offset is READ from CSS rather than passed in, so the amount of fixed chrome to clear
//   stays declared in one place per component and no TypeScript knows the shell's dimensions.
//   That read is also why the viewport assumption above matters: getBoundingClientRect is
//   viewport-relative, so inside a consumer's own overflow container it measures the wrong box.
// - The early return is what stops a list sitting BELOW other page content (a table inside a
//   details form) from shoving that content off-screen when it was already visible.
// - The early return is an explicit test, not `block: 'nearest'`. Nobody could confirm what
//   'nearest' does when the element overruns the viewport at both edges: the published CSSOM
//   View copies stop before that algorithm. The explicit test is two lines, and a spec holds it.
// - `behavior: 'instant'` overrides the element's CSS `scroll-behavior`; `'auto'` defers to it,
//   so an app setting `html { scroll-behavior: smooth }` would animate every call.
export function scrollElementIntoViewIfAboveViewport(element: HTMLElement): void {
  const offset = parseFloat(getComputedStyle(element).scrollMarginTop) || 0;
  if (element.getBoundingClientRect().top >= offset) return;

  element.scrollIntoView({
    block: 'start',
    inline: 'nearest',
    behavior: 'instant',
  });
}
