// The test times of the .NET and Angular checks (run.mjs), over fake commands that write what
// `dotnet test` and Karma write.

import assert from "node:assert/strict";
import { existsSync, mkdtempSync, readdirSync, readFileSync, rmSync } from "node:fs";
import { createRequire } from "node:module";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { after, test } from "node:test";
import { fileURLToPath } from "node:url";

import { main } from "./run.mjs";
import { durationSeconds, TEST_TIMES_DIR_VARIABLE, trxTests } from "./times.mjs";

const require = createRequire(import.meta.url);
const reporterPath = fileURLToPath(new URL("./karma-reporter.cjs", import.meta.url));
const { testTimesReporter } = require(reporterPath);

const scratch = mkdtempSync(join(tmpdir(), "test-times-test-"));
after(() => rmSync(scratch, { recursive: true, force: true }));
let made = 0;
const folder = () => join(scratch, String(made++));

const result = (name, duration) =>
  `<UnitTestResult executionId="e" testId="t" testName="${name}" computerName="box" duration="${duration}" outcome="Passed" />`;

/** A TRX file of `results` (result's), as `dotnet test --logger trx` writes it. */
const trx = (...results) => `<?xml version="1.0" encoding="utf-8"?>
<TestRun id="r" name="run" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Times creation="2026-12-17T15:53:55.58+00:00" start="2026-12-17T15:53:54.46+00:00" finish="2026-12-17T15:53:57.94+00:00" />
  <Results>
    ${results.join("\n    ")}
  </Results>
</TestRun>`;

/** A command that writes `files` (name to text) to `dir`, burns `cpuMs` of processor time, and exits with `code`. */
const writing = (dir, files, { cpuMs = 0, code = 0 } = {}) => [
  process.execPath,
  "-e",
  `const fs = require("node:fs"); fs.mkdirSync(${JSON.stringify(dir)}, { recursive: true });
   for (const [name, text] of Object.entries(${JSON.stringify(files)})) fs.writeFileSync(require("node:path").join(${JSON.stringify(dir)}, name), text);
   const until = performance.now() + ${cpuMs}; while (performance.now() < until);
   process.exit(${code});`,
];

/** A command that runs Karma's side: the reporter that karma.conf adds, given `specs`. */
const karma = (specs) => [
  process.execPath,
  "-e",
  `const reporter = require(${JSON.stringify(reporterPath)}).testTimesReporter();
   if (!reporter) process.exit(3);
   const [, Reporter] = reporter.plugin["reporter:test-times"];
   const instance = new Reporter();
   for (const spec of ${JSON.stringify(specs)}) instance.onSpecComplete({}, spec);
   instance.onRunComplete();`,
];

const spec = (suite, description, time, extra = {}) => ({ suite, description, time, skipped: false, ...extra });

const readSuite = (dir, suite) => JSON.parse(readFileSync(join(dir, `${suite}.json`), "utf8"));

test("the .NET check writes each test's time to the folder that the variable names", async () => {
  const [trxDir, timesDir] = [folder(), folder()];
  const command = writing(trxDir, {
    "a.trx": trx(result("Lib.Tests.ParserTests.Parses_a_date", "00:00:00.0400000")),
    "b.trx": trx(result("Lib.Tests.CacheTests.Expires", "00:00:01.2500000")),
  }, { cpuMs: 300 });

  const code = await main(["--check", ".NET tests", "--suite", "dotnet-test", "--trx", trxDir, "--", ...command], { ...process.env, [TEST_TIMES_DIR_VARIABLE]: timesDir });

  assert.equal(code, 0);
  assert.deepEqual(readdirSync(timesDir), ["dotnet-test.json"]);
  const suite = readSuite(timesDir, "dotnet-test");
  assert.equal(suite.check, ".NET tests");
  assert.equal(suite.suite, "dotnet-test");
  assert.deepEqual(suite.tests, [
    { id: "Lib.Tests.ParserTests.Parses_a_date", seconds: 0.04 },
    { id: "Lib.Tests.CacheTests.Expires", seconds: 1.25 },
  ]);
  assert.deepEqual(suite.files, []);
  assert.ok(suite.seconds >= 0.3, `wall time ${suite.seconds} s`);
  assert.ok(suite.cpuSeconds >= 0.2, `processor time ${suite.cpuSeconds} s`);
});

test("the Angular check writes each spec's time to the folder that the variable names", async () => {
  const timesDir = folder();
  const command = karma([
    spec(["DateParser", "with a time zone"], "keeps the offset", 120),
    spec(["Cache"], "expires", 8),
    spec(["Cache"], "is skipped", 0, { skipped: true }),
  ]);

  const code = await main(["--check", "Angular tests", "--suite", "karma", "--karma", "--", ...command], { ...process.env, [TEST_TIMES_DIR_VARIABLE]: timesDir });

  assert.equal(code, 0);
  assert.deepEqual(readdirSync(timesDir), ["karma.json"]);
  const suite = readSuite(timesDir, "karma");
  assert.equal(suite.check, "Angular tests");
  assert.deepEqual(suite.tests, [
    { id: "DateParser with a time zone keeps the offset", seconds: 0.12 },
    { id: "Cache expires", seconds: 0.008 },
  ]);
  assert.equal(typeof suite.seconds, "number");
});

test("with the variable unset, neither check writes anything, and each exits with its command's code", async () => {
  const env = { ...process.env };
  delete env[TEST_TIMES_DIR_VARIABLE];
  const trxDir = folder();

  const dotnet = await main(["--check", ".NET tests", "--suite", "dotnet-test", "--trx", trxDir, "--", ...writing(trxDir, { "a.trx": trx(result("A.B", "00:00:01")) }, { code: 1 })], env);
  // The reporter is not added, so the fake Karma exits 3.
  const angular = await main(["--check", "Angular tests", "--suite", "karma", "--karma", "--", ...karma([spec(["A"], "b", 1)])], env);

  assert.equal(dotnet, 1);
  assert.equal(angular, 3);
  assert.equal(testTimesReporter(env), null);
  assert.deepEqual(readdirSync(trxDir), ["a.trx"]);
});

test("a red run still keeps its times and gives its command's exit code", async () => {
  const [trxDir, timesDir] = [folder(), folder()];

  const code = await main(["--check", ".NET tests", "--suite", "dotnet-test", "--trx", trxDir, "--", ...writing(trxDir, { "a.trx": trx(result("A.B", "00:00:02")) }, { code: 1 })], { ...process.env, [TEST_TIMES_DIR_VARIABLE]: timesDir });

  assert.equal(code, 1);
  assert.deepEqual(readSuite(timesDir, "dotnet-test").tests, [{ id: "A.B", seconds: 2 }]);
});

test("a theory of two rows keeps the time of both, and rows that share one name are summed", async () => {
  const [trxDir, timesDir] = [folder(), folder()];
  const theory = "Lib.Tests.TokenTests.Rejects_a_blank_value";
  const command = writing(trxDir, {
    "a.trx": trx(
      result(`${theory}(value: &quot;&quot;)`, "00:00:00.0042446"),
      result(`${theory}(value: &quot;   &quot;)`, "00:00:00.0115327"),
      result("Lib.Tests.TokenTests.Same_name", "00:00:00.5000000"),
      result("Lib.Tests.TokenTests.Same_name", "00:00:00.2500000"),
    ),
  });

  await main(["--check", ".NET tests", "--suite", "dotnet-test", "--trx", trxDir, "--", ...command], { ...process.env, [TEST_TIMES_DIR_VARIABLE]: timesDir });

  assert.deepEqual(readSuite(timesDir, "dotnet-test").tests, [
    { id: `${theory}(value: "")`, seconds: 0.004245 },
    { id: `${theory}(value: "   ")`, seconds: 0.011533 },
    { id: "Lib.Tests.TokenTests.Same_name", seconds: 0.75 },
  ]);
});

test("the Angular check sums specs that share one full name", async () => {
  const timesDir = folder();

  await main(["--check", "Angular tests", "--suite", "karma", "--karma", "--", ...karma([spec(["A"], "b", 100), spec(["A"], "b", 50)])], { ...process.env, [TEST_TIMES_DIR_VARIABLE]: timesDir });

  assert.deepEqual(readSuite(timesDir, "karma").tests, [{ id: "A b", seconds: 0.15 }]);
});

test("a result that did not run has no duration and is left out", () => {
  assert.deepEqual(trxTests(trx(`<UnitTestResult testName="A.Skipped" outcome="NotExecuted" />`, result("A.Ran", "00:00:00.5"))), [{ id: "A.Ran", seconds: 0.5 }]);
});

test("a TRX duration of more than a day is read in full", () => {
  assert.equal(durationSeconds("1.02:03:04.5"), 93784.5);
  assert.equal(durationSeconds("soon"), null);
});

test("a wrong call runs nothing and exits 2", async () => {
  const timesDir = folder();
  const env = { ...process.env, [TEST_TIMES_DIR_VARIABLE]: timesDir };

  assert.equal(await main(["--check", "x", "--suite", "y", "--", "true"], env), 2);
  assert.equal(await main(["--check", "x", "--suite", "y", "--trx", "d", "--karma", "--", "true"], env), 2);
  assert.equal(await main(["--suite", "y", "--karma", "--", "true"], env), 2);
  assert.equal(existsSync(timesDir), false);
});
