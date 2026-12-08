import { computed, signal, Signal } from '@angular/core';

import { FilterRule } from '../entities/filter-rule';
import { MatchModeCodes } from '../enums/match-mode-enum-codes';
import { ALLOWED_OPERATORS, FilterValueKind } from './allowed-operators';
import { constraintEquals, isBlank, reviveValue, StoredConstraint } from './constraint-values';
import { FilterDefinition, FilterOption } from './filter-definitions';
import {
  defaultOperatorOf,
  OfferedOperators,
  offeredOperators,
  operatorPhraseKey,
} from './filter-operators';
import { AppliedFilter, FilterConstraint, FilterSnapshot } from './filter-source';

/**
 * The filter engine. It knows nothing about columns: a filter has an id, a value type and a
 * constraint, and that is the entire vocabulary.
 */
export function createFilterStore<
  TDefs extends Record<string, FilterDefinition<FilterValueKind>>,
>(definitions: TDefs) {
  // Per-filter offered operators, resolved ONCE per declaration — so an invalid narrowing is
  // said once, not on every editor open — and re-resolved only where the inputs can actually
  // change: `setOptions`, because options' PRESENCE flips a filter between pick-list (`In`) and
  // plain operators. A per-store Map rather than the module-level WeakMap this first shipped
  // as: that memo was keyed on a definition object consumers mutate, so late-filled options
  // could freeze a filter's operators at the wrong answer.
  const offered = new Map<keyof TDefs, OfferedOperators>();
  for (const id of Object.keys(definitions) as (keyof TDefs)[]) {
    offered.set(id, offeredOperators(definitions[id]));
  }

  /** The operator applied when nobody picked one (`defaultOperatorOf`). */
  const defaultOperatorFor = (id: keyof TDefs): MatchModeCodes =>
    defaultOperatorOf(definitions[id], offered.get(id)!.codes);

  // Two stores, and the split is the whole point: `set` writes a DRAFT, `commit` publishes it.
  // A chip drawn off a draft would repeat the mistake the header's filter icon already shipped —
  // claiming the grid is narrowed on the first keystroke. Controls that apply on change
  // (multiselect, boolean, date) call both at once; a text box commits on Enter or blur.
  const drafts = signal<ReadonlyMap<keyof TDefs, StoredConstraint>>(new Map());

  const writeDraft = (id: keyof TDefs, constraint: StoredConstraint | null) => {
    const next = new Map(drafts());
    if (constraint === null) next.delete(id);
    else next.set(id, constraint);
    drafts.set(next);
  };
  const committed = signal<ReadonlyMap<keyof TDefs, StoredConstraint>>(
    new Map(),
  );

  const applied: Signal<AppliedFilter[]> = computed(() =>
    [...committed()].map(([id, constraint]) => ({
      id: id as string,
      label: definitions[id].label,
      kind: definitions[id].kind,
      operator: constraint.operator,
      operatorPhraseKey: operatorPhraseKey(definitions[id].kind, constraint.operator),
      value: constraint.value,
    })),
  );

  const store = {
    definitions,
    applied,

    /**
     * A handle bound to one filter. This is the PLACEMENT api: it needs nothing from the component
     * tree, so the same filter can be driven from the bar, from a header cell, or from a drawer
     * rendered at app root. `value` is the DRAFT — a control shows what was typed, not what was
     * applied; `applied()` is the other question and the bar asks that one.
     */
    get<K extends keyof TDefs>(id: K) {
      return {
        id: id as string,
        label: definitions[id].label,
        kind: definitions[id].kind,
        value: computed(() => drafts().get(id)?.value),
        operator: computed(() => drafts().get(id)?.operator),
        // Getters, not snapshots: options can land AFTER a handle is taken — the bar's editor
        // holds one for the life of the popover, and an app may fill its lookups asynchronously —
        // and a snapshot left an already-open pick-list empty until it was reopened. The
        // operator list rides along, since setOptions can flip it to `In`.
        get operators() {
          return offered.get(id)!.options;
        },
        get defaultOperator() {
          return defaultOperatorFor(id);
        },
        get options() {
          return definitions[id].options;
        },
        set: (constraint: FilterConstraint<TDefs[K]['kind']>) =>
          store.set(id, constraint),
        commit: () => store.commit(id),
        reset: () => store.reset(id),
      };
    },

    /**
     * The ONE seam for choices that arrive after the store is built (a consuming app fills its pick-lists
     * from lookups that race a deploy). Never write `definitions[id].options` by hand: options'
     * PRESENCE is what makes a filter a pick-list, so the setter also re-resolves the offered
     * operators — a hand write would leave a late-filled filter offering `Equals` on a control
     * that emits a list.
     */
    setOptions<K extends keyof TDefs>(id: K, options: FilterOption[]): void {
      definitions[id].options = options;
      offered.set(id, offeredOperators(definitions[id]));
    },

    set<K extends keyof TDefs>(
      id: K,
      constraint: FilterConstraint<TDefs[K]['kind']>,
    ): void {
      const kind = definitions[id].kind;

      // Throws rather than logging and ignoring, which is what `computeMatchModes` does for a
      // column's OFFERED match modes. Different stakes: that one narrows a dropdown, so a bad
      // entry merely fails to show, while this one assembles a QUERY — dropping it silently would
      // leave the operator looking at unfiltered rows believing they are filtered.
      if (!ALLOWED_OPERATORS[kind].includes(constraint.operator as never)) {
        throw new Error(
          `Filter '${String(id)}' is ${kind}, which does not accept the '${constraint.operator}' ` +
            `operator (allowed: ${ALLOWED_OPERATORS[kind].join(', ')}). The generated paginator ` +
            `answers an unsupported match mode with InvalidMatchMode.`,
        );
      }

      writeDraft(id, constraint);
    },

    /**
     * `set` + `commit` in one breath — the shape every PROGRAMMATIC write takes (a view's
     * `apply`, the sheet flow). The split API stays for controls, where draft-on-type /
     * publish-on-Apply is the point; but a bare `set` whose `commit` is forgotten (or written
     * with the wrong id — the pair repeats the string twice) fails silently: the draft is
     * written, nothing is published, and a view narrows by nothing under a labelled tab.
     */
    setAndCommit<K extends keyof TDefs>(
      id: K,
      constraint: FilterConstraint<TDefs[K]['kind']>,
    ): void {
      store.set(id, constraint);
      store.commit(id);
    },

    /**
     * Publishes the draft. A blanked draft REMOVES the constraint rather than committing an empty
     * one, so `applied()` and the payload agree: no chip, no key, no `contains ''`.
     */
    commit<K extends keyof TDefs>(id: K): void {
      const draft = drafts().get(id);
      const current = committed();
      const shouldRemove = draft === undefined || isBlank(draft.value);

      // A new Map is a new identity even with identical contents, and everything downstream
      // reacts to identity — so a no-op commit would spend a request. The bail compares the
      // CONSTRAINT, not the draft object: every set() builds a fresh draft, and the case that
      // matters is an identical value re-committed (see valueEquals).
      if (shouldRemove ? !current.has(id) : constraintEquals(current.get(id), draft)) return;

      const next = new Map(current);
      if (shouldRemove) next.delete(id);
      else next.set(id, draft);

      committed.set(next);
    },

    /**
     * The chip's `x`. Drops the DRAFT as well as the committed constraint: a surviving draft
     * leaves the control still showing the cleared text, and the next commit would restore a
     * filter nobody re-typed.
     */
    reset<K extends keyof TDefs>(id: K): void {
      if (drafts().has(id)) writeDraft(id, null);
      if (!committed().has(id)) return;

      const next = new Map(committed());
      next.delete(id);
      committed.set(next);
    },

    /**
     * The applied set, plain enough to store. Drafts are deliberately NOT included: a half-typed
     * value is not a state anyone should come back to, and the bar's whole claim is that what it
     * shows is what narrows the grid.
     */
    snapshot(): FilterSnapshot {
      const snapshot: FilterSnapshot = {};

      for (const [id, constraint] of committed()) {
        snapshot[id as string] = {
          operator: constraint.operator,
          value: constraint.value,
        };
      }

      return snapshot;
    },

    /**
     * Replaces the applied set. The drafts are written too, so reopening a restored chip shows
     * the value it is filtering by rather than an empty control.
     *
     * Ids the store no longer declares are dropped rather than carried: a filter removed from the
     * declaration in a later release would otherwise ride every request from anyone whose storage
     * still held it, with no chip able to name it and no way to clear it from the UI.
     * A saved operator can also outlive its filter kind and must be checked before reuse.
     */
    restore(snapshot: FilterSnapshot): void {
      const next = new Map<keyof TDefs, StoredConstraint>();

      for (const [id, constraint] of Object.entries(snapshot ?? {})) {
        if (!Object.hasOwn(definitions, id)) continue;

        const kind = definitions[id].kind;
        const allowed: readonly MatchModeCodes[] = ALLOWED_OPERATORS[kind];
        if (!allowed.includes(constraint.operator)) {
          console.error(
            `Filter '${id}' dropped the persisted '${constraint.operator}' operator because '${kind}' filters do not support it.`,
          );
          continue;
        }

        next.set(id as keyof TDefs, {
          operator: constraint.operator,
          value: reviveValue(constraint.value),
        });
      }

      drafts.set(new Map(next));
      committed.set(next);
    },

    /** The bar's "Clear all". `reset` for every filter, drafts included. */
    clear(): void {
      if (drafts().size > 0) drafts.set(new Map());
      if (committed().size > 0) committed.set(new Map());
    },

    /** The `filters` half of `Filter` — what the generated paginator reads. */
    toFilterPayload(): Record<string, FilterRule[]> {
      const payload: Record<string, FilterRule[]> = {};

      for (const [id, constraint] of committed()) {
        payload[id as string] = [
          { matchMode: constraint.operator, value: constraint.value } as FilterRule,
        ];
      }

      return payload;
    },
  };

  return store;
}
