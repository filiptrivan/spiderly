// The CLI test's Failing items (items.mjs): a red run names what failed, so the Merge queue can tell
// a change's new failure from one the Base branch tip has too.
//
//   node --test tools/cli-test/items.test.mjs

import assert from "node:assert/strict";
import { test } from "node:test";

import { itemLine, playwrightItems, reachedBy, stepItem, tailOf } from "./items.mjs";

/** A Playwright JSON report, cut to the fields items.mjs reads: one file with a passed, a failed and a flaky spec. */
const REPORT = {
  suites: [
    {
      title: "specs/product-crud.spec.ts",
      file: "specs/product-crud.spec.ts",
      specs: [{ title: "lists products", ok: true, file: "specs/product-crud.spec.ts", line: 4 }],
      suites: [
        {
          title: "Product CRUD",
          file: "specs/product-crud.spec.ts",
          specs: [
            { title: "creates a product", ok: false, file: "specs/product-crud.spec.ts", line: 12 },
            { title: "deletes a product", ok: true, file: "specs/product-crud.spec.ts", line: 30 },
          ],
        },
      ],
    },
  ],
};

test("a failed Playwright spec is a test item of its spec file in this repo, named by its describe and its title", () => {
  assert.deepEqual(playwrightItems(REPORT), [
    { kind: "test", file: "tests/e2e-fixtures/frontend/tests/e2e/specs/product-crud.spec.ts", name: "Product CRUD > creates a product", line: 12 },
  ]);
});

test("a green report gives no item", () => {
  assert.deepEqual(playwrightItems({ suites: [{ title: "a.spec.ts", file: "a.spec.ts", specs: [{ title: "t", ok: true, file: "a.spec.ts", line: 1 }] }] }), []);
});

test("a failed step is a check item named after the check and the step, which prints as a Failing item line", () => {
  assert.equal(
    itemLine(stepItem("spiderly init", "Failed to restore NuGet packages")),
    '::failing-item::{"kind":"check","name":"Test CLI Generated Application: spiderly init","message":"Failed to restore NuGet packages"}',
  );
});

test("a change reaches the check when one of its paths matches one of the check's patterns", () => {
  const reaches = ["^Spiderly\\.CLI/", "^tests/e2e-fixtures/"];
  assert.equal(reachedBy(reaches, ["docs/x.md", "Spiderly.CLI/Commands/InitCommand.cs"]), true);
  assert.equal(reachedBy(reaches, ["docs/x.md"]), false);
  assert.equal(reachedBy(undefined, ["docs/x.md"]), true);
});

test("a failed step's message keeps its error lines, which a build's warnings would push out of a tail", () => {
  const output = ["a.cs(1,1): error NU5026: a file to pack was not found", ...Array.from({ length: 40 }, (_, at) => `b.cs(${at + 1},1): warning RS2008: release tracking`), "Build FAILED."].join("\n");
  assert.equal(tailOf(output), "a.cs(1,1): error NU5026: a file to pack was not found");
  assert.equal(tailOf("one\ntwo\nthree", 2), "two\nthree");
});
