import { MatchModeCodes } from '../enums/match-mode-enum-codes';

/** What the store's maps hold. The public generic precision is for the CALLER; internally it is noise. */
export interface StoredConstraint {
  operator: MatchModeCodes;
  value: unknown;
}

/**
 * A blanked value is NOT a constraint. `contains ''` matches every row, so emitting one would
 * narrow nothing while the bar claims the grid is filtered.
 */
export function isBlank(value: unknown): boolean {
  if (value === null || value === undefined) return true;
  if (typeof value === 'string') return value.trim() === '';
  if (Array.isArray(value)) return value.length === 0;
  // A half-typed datepicker yields an Invalid Date, which JSON.stringify writes as `null`.
  if (value instanceof Date) return Number.isNaN(value.getTime());

  return false;
}

/**
 * Whether two constraint values are the same QUESTION. Identity is not it: every `set` builds a
 * fresh draft, a multiselect hands back a fresh array per change, and two Dates at one instant
 * are one constraint. This is what `commit` bails on, so a paste-over-itself or a double Apply
 * cannot spend a request — the rule a consuming app's order list used to hand-roll as `lastCommittedTerm`.
 */
function valueEquals(a: unknown, b: unknown): boolean {
  if (a === b) return true;
  if (a instanceof Date && b instanceof Date) return a.getTime() === b.getTime();
  if (Array.isArray(a) && Array.isArray(b)) {
    return a.length === b.length && a.every((item, i) => valueEquals(item, b[i]));
  }

  return false;
}

export function constraintEquals(
  a: StoredConstraint | undefined,
  b: StoredConstraint,
): boolean {
  return a != null && a.operator === b.operator && valueEquals(a.value, b.value);
}

/** The shape `Date.toJSON` writes, which is the only value here JSON cannot round-trip itself. */
const ISO_DATE = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$/;

/** A snapshot's value as it was before `JSON.stringify`: its ISO date strings become Dates again. */
export function reviveValue(value: unknown): unknown {
  if (typeof value === 'string' && ISO_DATE.test(value)) return new Date(value);
  if (Array.isArray(value)) return value.map(reviveValue);

  return value;
}
