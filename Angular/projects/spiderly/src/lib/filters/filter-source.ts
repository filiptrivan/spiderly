import { Signal } from '@angular/core';

import { FilterRule } from '../entities/filter-rule';
import { MatchModeCodes } from '../enums/match-mode-enum-codes';
import type { ALLOWED_OPERATORS, FilterValueKind } from './allowed-operators';
import { FilterDefinition, FilterOption } from './filter-definitions';
import { OperatorOption } from './filter-operators';

/** The value each kind carries. Exhaustive over the kinds by construction. */
interface ValueByKind {
  text: string;
  number: number;
  boolean: boolean;
  date: Date;
}

/**
 * `In` is the only multi-valued operator MatchModeCodes has, so it is the only one whose value is
 * a list. Distributing over the operator union yields a discriminated union rather than a loose
 * `T | T[]`, so `{ operator: Equals, value: [2, 3] }` is a compile error rather than a query the
 * paginator answers in some way nobody predicted.
 */
type ConstraintFor<TKind extends FilterValueKind, TOperator> =
  TOperator extends MatchModeCodes.In
    ? { operator: TOperator; value: ValueByKind[TKind][] | null | undefined }
    : { operator: TOperator; value: ValueByKind[TKind] | null | undefined };

/**
 * The kind is what carries BOTH halves — which operators are legal and what the value is. It has
 * to stay a literal all the way from the factory to here: typing the definition's `kind` as the
 * widened `FilterValueKind` silently allows every operator on every filter, which is the shape
 * this first had (the runtime guard still fired, so only a `@ts-expect-error` pin caught it).
 */
export type FilterConstraint<TKind extends FilterValueKind> = ConstraintFor<
  TKind,
  (typeof ALLOWED_OPERATORS)[TKind][number]
>;

/** One filter, addressed on its own. The placement API, and what the bar's editor drives. */
export interface FilterHandle {
  id: string;
  label: string;
  kind: FilterValueKind;
  /** The DRAFT — what a control shows. `applied()` answers the other question. */
  value: Signal<unknown>;
  operator: Signal<MatchModeCodes | undefined>;
  /** Every operator this filter accepts, in display order. */
  operators: OperatorOption[];
  /** Applied when nobody picked an operator. */
  defaultOperator: MatchModeCodes;
  /** The tickable choices, when this filter declares any. */
  options?: FilterOption[];
  set(constraint: { operator: MatchModeCodes; value: unknown }): void;
  commit(): void;
  reset(): void;
}

/**
 * What the CHIP BAR needs from a store, and no more: it reads the applied set and removes from it.
 * Narrow on purpose — it keeps the bar free of the store's generics, so the bar renders any store
 * without the two types having to agree on filter ids.
 */
export interface FilterBarSource {
  /** Every DECLARED filter, which is what "+ Filter" offers — not every visible column. */
  definitions: Record<string, FilterDefinition<FilterValueKind>>;
  applied: Signal<AppliedFilter[]>;
  get(id: string): FilterHandle;
  reset(id: string): void;
  clear(): void;
}

/** What the TABLE needs: the bar's half, plus the payload it sends to the paginator. */
export interface FilterSource extends FilterBarSource {
  toFilterPayload(): Record<string, FilterRule[]>;
  /** The applied set as plain JSON, for whoever owns this table's persisted state. */
  snapshot(): FilterSnapshot;
  /** Replaces the applied set, and the drafts with it so every control agrees with its chip. */
  restore(snapshot: FilterSnapshot): void;
}

/** The applied constraints in a form that survives `JSON.stringify`. */
export type FilterSnapshot = Record<
  string,
  { operator: MatchModeCodes; value: unknown }
>;

/** One applied constraint, in the shape the chip bar draws. */
export interface AppliedFilter {
  id: string;
  label: string;
  /** The bar reads this to word the chip — `String(false)` would print "false" at an operator. */
  kind: FilterValueKind;
  operator: MatchModeCodes;
  /**
   * Transloco key for the chip's middle word. Without it a chip reads "Firma Elektromont", which
   * leaves the reader to guess whether the grid is narrowed by `contains` or by `equals` — very
   * different sets for one typed value, on a surface whose only claim is that it cannot lie.
   */
  operatorPhraseKey: string;
  value: unknown;
}
