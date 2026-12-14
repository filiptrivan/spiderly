import { MatchModeCodes } from '../enums/match-mode-enum-codes';
import { ALLOWED_OPERATORS, FilterValueKind } from './allowed-operators';
import { FilterDefinition } from './filter-definitions';

/**
 * Transloco keys for the operator a control offers. The keys live in the library's `spiderly` scope
 * (`i18n/en.json`), so one operator cannot be worded two ways in one admin. The wording is per KIND
 * on purpose: `LessThan` reads "Less than" for a number and "Dates before" for a date.
 *
 * The operator TABLE itself lives in `allowed-operators.ts`, the one telling both consumers
 * derive from (this module's runtime lists, `FilterRule`'s compile-time union).
 */
interface OperatorWords {
  /** The picker's option label. */
  pickerKey: string;
  /**
   * The chip's inline phrase, which cannot reuse the picker key: those are capitalised option
   * labels and one of them is a plural noun, so a chip would read "Datum Datumi pre 1.9." A chip
   * is a sentence — "Firma sadrži Elektromont" — and needs its own words.
   */
  phraseKey: string;
}

/**
 * A person sees each key's VALUE from the library's `spiderly` scope, never the key. So
 * code that matches an option (an e2e test, conditional logic) matches its rendered label, and a
 * key renamed without its value breaks that code silently. `TsContractMirrorTests.cs` fails when
 * a key here has no value in the library's `i18n/en.json`.
 */
const OPERATOR_WORDS: Record<
  FilterValueKind,
  Partial<Record<MatchModeCodes, OperatorWords>>
> = {
  text: {
    [MatchModeCodes.StartsWith]: {
      pickerKey: 'spiderly.StartsWith',
      phraseKey: 'spiderly.FilterChipStartsWith',
    },
    [MatchModeCodes.Contains]: {
      pickerKey: 'spiderly.Contains',
      phraseKey: 'spiderly.FilterChipContains',
    },
    [MatchModeCodes.Equals]: {
      pickerKey: 'spiderly.Equals',
      phraseKey: 'spiderly.FilterChipEquals',
    },
    // No `In` for text: ALLOWED_OPERATORS.text does not carry it, so the entry was unreachable —
    // and it made `textFilter({ options })` look supported when the store throws on it.
  },
  number: {
    [MatchModeCodes.Equals]: {
      pickerKey: 'spiderly.Equals',
      phraseKey: 'spiderly.FilterChipEquals',
    },
    [MatchModeCodes.GreaterThan]: {
      pickerKey: 'spiderly.MoreThan',
      phraseKey: 'spiderly.FilterChipGreaterThan',
    },
    [MatchModeCodes.LessThan]: {
      pickerKey: 'spiderly.LessThan',
      phraseKey: 'spiderly.FilterChipLessThan',
    },
    // The picker never renders for a pick-list (one operator), but the CHIP always does.
    [MatchModeCodes.In]: { pickerKey: 'spiderly.In', phraseKey: 'spiderly.FilterChipIn' },
  },
  boolean: {
    [MatchModeCodes.Equals]: {
      pickerKey: 'spiderly.Equals',
      phraseKey: 'spiderly.FilterChipEquals',
    },
  },
  date: {
    [MatchModeCodes.Equals]: {
      pickerKey: 'spiderly.OnDate',
      phraseKey: 'spiderly.FilterChipEquals',
    },
    [MatchModeCodes.LessThan]: {
      pickerKey: 'spiderly.DatesBefore',
      phraseKey: 'spiderly.FilterChipBefore',
    },
    [MatchModeCodes.GreaterThan]: {
      pickerKey: 'spiderly.DatesAfter',
      phraseKey: 'spiderly.FilterChipAfter',
    },
  },
};

export interface OperatorOption {
  value: MatchModeCodes;
  /** Transloco key, resolved by the control — the store holds no translations. */
  labelKey: string;
}

/**
 * `In` and options are the same fact seen from two sides: `In` needs a list of values, and the
 * editor only draws one when the filter declares options. So options mean `In` and nothing else,
 * and their absence rules `In` out — offering it on a plain number filter would hand the
 * operator a mode with no control behind it.
 *
 * Widened first: the per-kind tuples are literal, so `boolean`'s `[Equals]` makes the `In`
 * comparison a "no overlap" error rather than an empty result.
 */
function baseOperators(
  kind: FilterValueKind,
  hasOptions: boolean,
): readonly MatchModeCodes[] {
  const accepted: readonly MatchModeCodes[] = ALLOWED_OPERATORS[kind];

  return accepted.filter((value) =>
    hasOptions ? value === MatchModeCodes.In : value !== MatchModeCodes.In,
  );
}

function toOperatorOptions(
  kind: FilterValueKind,
  operators: readonly MatchModeCodes[],
): OperatorOption[] {
  return operators.map((value) => ({
    value,
    labelKey: OPERATOR_WORDS[kind][value]?.pickerKey ?? value,
  }));
}

/**
 * A KIND's operator picker options, for callers with no filter behind them — on 2026-12-08 that
 * is `spiderly-data-view`, whose own filter config derives its operator lists here instead of
 * hand-keeping copies (the drift `allowed-operators.ts` exists to end). Per-FILTER narrowing
 * is `offeredOperators`, which the store resolves once per declaration, so this cannot be
 * handed a fake definition to satisfy — that shape shipped once and interpolated an empty
 * filter name into its own error message.
 */
export function operatorOptionsForKind(
  kind: FilterValueKind,
  hasOptions = false,
): OperatorOption[] {
  return toOperatorOptions(kind, baseOperators(kind, hasOptions));
}

/** The operators one filter offers, in display order, as codes and as picker options. */
export interface OfferedOperators {
  codes: readonly MatchModeCodes[];
  options: OperatorOption[];
}

/**
 * One filter's offered operators: its kind's operators, narrowed by its declared `operators`.
 * The store calls it once per declaration, and again when `setOptions` flips the filter between
 * pick-list (`In`) and plain operators.
 */
export function offeredOperators(
  definition: FilterDefinition<FilterValueKind>,
): OfferedOperators {
  const base = baseOperators(definition.kind, definition.options != null);

  let codes: readonly MatchModeCodes[] = base;
  if (definition.operators?.length) {
    const survivors = definition.operators.filter((operator) =>
      base.includes(operator),
    );

    // Same polarity as the column path's computeMatchModes: a bad entry is dropped and said
    // out loud, and a narrowing that leaves nothing falls back to the full list — an editor
    // with no operators would be unusable, which is worse than an unwanted one. Mostly
    // unreachable now that FilterConfig types `operators` per kind; kept for dynamically
    // built arrays.
    if (survivors.length < definition.operators.length) {
      console.error(
        `Filter '${definition.label}' narrows to operators its ${definition.kind} kind does not ` +
          `offer (${definition.operators.join(', ')}; offered: ${base.join(', ')}). ` +
          `Unsupported entries are ignored${survivors.length ? '' : '; falling back to the full list'}.`,
      );
    }

    codes = survivors.length ? survivors : base;
  }

  return { codes, options: toOperatorOptions(definition.kind, codes) };
}

/**
 * The operator applied when nobody picked one, which has to be what a person MEANS by filling in
 * the control. `Contains` for a fragment typed into a box; `GreaterThan` for a date, never
 * `Equals` — a date equality against a TIMESTAMP matches only the row written in that exact
 * second, and answers with an empty grid rather than an error (a consuming app ran into this on all three
 * of its date columns, Filip 2026-08-28).
 */
export const DEFAULT_OPERATOR = {
  text: MatchModeCodes.Contains,
  number: MatchModeCodes.Equals,
  boolean: MatchModeCodes.Equals,
  date: MatchModeCodes.GreaterThan,
} as const satisfies Record<FilterValueKind, MatchModeCodes>;

/**
 * One filter's default operator, given what `offeredOperators` returned for it. Options mean
 * `In`, whatever the kind's default; a narrowed filter defaults to its FIRST offered operator.
 */
export function defaultOperatorOf(
  definition: FilterDefinition<FilterValueKind>,
  offered: OfferedOperators,
): MatchModeCodes {
  if (definition.options != null) return MatchModeCodes.In;

  return definition.operators?.length
    ? offered.codes[0]
    : DEFAULT_OPERATOR[definition.kind];
}

/** The Transloco key of a chip's middle word: "Firma sadrži Elektromont". */
export function operatorPhraseKey(
  kind: FilterValueKind,
  operator: MatchModeCodes,
): string {
  return OPERATOR_WORDS[kind][operator]?.phraseKey ?? operator;
}
