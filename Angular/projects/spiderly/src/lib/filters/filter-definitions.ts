import { MatchModeCodes } from '../enums/match-mode-enum-codes';
import { AllowedOperatorFor, FilterValueKind } from './allowed-operators';

/** One tickable choice. `value` is the filter's own value type — an id, not a display string. */
export interface FilterOption {
  value: unknown;
  label: string;
}

/**
 * A filter declaration. It carries its VALUE type, never a UI control name — that separation is
 * the whole point: `multiselect` is a control, and it emits `In`, which `AllowedMatchModes` allows
 * on a number and forbids on a string. Conflating the two is what shipped a consuming app's string code column as
 * a text filter with a hand-written comment instead of a compile error.
 */
export interface FilterDefinition<TKind extends FilterValueKind = FilterValueKind> {
  kind: TKind;
  label: string;
  /**
   * Declaring options turns this filter into a pick-list, which means `In` — the same rule as the
   * table's `[filters]`, where the SHAPE of what is supplied decides, not a mode flag. It is also
   * the only way "Processing OR PreparingForShipping" can be expressed at all.
   */
  options?: FilterOption[];
  /** Offered-operator narrowing; semantics on `FilterConfig.operators`, the factories' door. */
  operators?: MatchModeCodes[];
  /** Whether "+ Filter" offers it; semantics on `FilterConfig.offered`, the factories' door. */
  offered?: boolean;
}

/**
 * What every factory takes, so narrowing does not have to be re-plumbed per factory (its adjacent
 * asymmetry — `options` on `numberFilter` only — is FORCED and documented there; this one is not).
 *
 * `operators` narrows what the editor OFFERS, in display order; the first entry becomes the
 * default. Typed per kind, so declaring an operator the kind cannot answer is a build error at
 * the declaration — the store's runtime drop-and-report covers only what dodges the type system
 * (a dynamically built array). The store still accepts every wire-legal operator on restore, so
 * an old persisted constraint keeps filtering: the narrowing shapes the controls, not the
 * contract. The forcing case: date-equality against a timestamp matches one second and answers
 * with an empty grid, so a consuming app's order dates offer only "posle"/"pre".
 */
interface FilterConfig<TKind extends FilterValueKind> {
  label: string;
  operators?: AllowedOperatorFor<TKind>[];
  /**
   * `false` keeps the filter out of the bar's "+ Filter" menu — for a filter with a DEDICATED
   * control somewhere on the page (a consuming app's order search box is a placement of the store's
   * `mixedSearch`), where the generic entry point would give one question two homes. The chip
   * still renders when the filter is applied, so the bar's claim to list every constraint holds.
   */
  offered?: boolean;
}

export function textFilter(config: FilterConfig<'text'>): FilterDefinition<'text'> {
  return {
    kind: 'text',
    label: config.label,
    operators: config.operators,
    offered: config.offered,
  };
}

/**
 * Only a NUMBER filter accepts options, and the asymmetry is forced rather than chosen: options
 * mean `In`, and `In` is the one operator ALLOWED_OPERATORS grants to numbers alone — because the
 * generated paginator answers it with InvalidMatchMode on a string column. A text pick-list used
 * to type-check and then throw at the first `set`.
 */
export function numberFilter(
  config: FilterConfig<'number'> & { options?: FilterOption[] },
): FilterDefinition<'number'> {
  return {
    kind: 'number',
    label: config.label,
    options: config.options,
    operators: config.operators,
    offered: config.offered,
  };
}

export function booleanFilter(
  config: FilterConfig<'boolean'>,
): FilterDefinition<'boolean'> {
  return {
    kind: 'boolean',
    label: config.label,
    operators: config.operators,
    offered: config.offered,
  };
}

export function dateFilter(config: FilterConfig<'date'>): FilterDefinition<'date'> {
  return {
    kind: 'date',
    label: config.label,
    operators: config.operators,
    offered: config.offered,
  };
}
