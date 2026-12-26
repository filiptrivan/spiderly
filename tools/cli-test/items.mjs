// The Failing items of the CLI test (cli-test.mjs), in the form of the umbrella's
// scripts/check-plan/failing-items.mjs: one `::failing-item::` line each, which the Merge queue
// compares with the Base branch tip's. A failed Playwright test is a `test` item of its spec file in
// this repo. A step that fails before the tests, such as `spiderly init` or the backend build, is a
// `check` item named after the step, since its errors name the generated app's files, outside this repo.

import { join } from "node:path";

/** The check's name, as `.pre-push-checks.json` gives it. */
export const CHECK = "Test CLI Generated Application";

/** What starts each Failing item's line. */
export const FAILING_ITEM_PREFIX = "::failing-item::";

/** Where the specs that Playwright runs from the generated app's `e2e/` folder lie in this repo (tests/e2e-fixtures/setup.sh copies them). */
export const E2E_SOURCE = "tests/e2e-fixtures/frontend/tests/e2e";

/** The line that prints `item`. */
export const itemLine = (item) => `${FAILING_ITEM_PREFIX}${JSON.stringify(item)}`;

/** The item of the step `step` that failed, `message` its last output. */
export const stepItem = (step, message) => ({ kind: "check", name: `${CHECK}: ${step}`, ...(message ? { message } : {}) });

/**
 * The item of each spec that failed in Playwright's JSON report `report`: its file as this repo holds
 * it, and its describe titles and its own title as its name. A spec that passed on a retry is no item.
 */
export function playwrightItems(report) {
  const items = [];
  const walk = (suite, titles) => {
    for (const spec of suite.specs ?? []) {
      if (spec.ok !== false) continue;
      items.push({ kind: "test", file: join(E2E_SOURCE, spec.file), name: [...titles, spec.title].join(" > "), ...(spec.line > 0 ? { line: spec.line } : {}) });
    }
    // A file's own suite is titled with its path, which the item's file already names.
    for (const child of suite.suites ?? []) walk(child, [...titles, child.title]);
  };
  for (const file of report.suites ?? []) walk(file, []);
  return items;
}

/** Whether a path of `changed` matches one of `reaches`, regular expressions as `.pre-push-checks.json` writes them. */
export const reachedBy = (reaches, changed) => !reaches || changed.some((path) => reaches.some((pattern) => new RegExp(pattern).test(path)));

/**
 * What a failed step's output says, in at most `count` lines: its error lines, each once, else its
 * last lines. A .NET build prints hundreds of warnings, which would push its errors out of a tail.
 */
export function tailOf(text, count = 30) {
  const lines = text.trimEnd().split("\n");
  const errors = [...new Set(lines.filter((line) => /\berror\b/i.test(line) && !/\bwarning\b/i.test(line)))];
  return (errors.length ? errors : lines).slice(-count).join("\n");
}
