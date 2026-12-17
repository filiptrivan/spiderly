// The test times of the .NET and Angular checks (run.mjs), over fake commands that write what
// `dotnet test` and Karma write.

import assert from "node:assert/strict";
import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { after, test } from "node:test";
import { fileURLToPath } from "node:url";

import { main } from "./run.mjs";
import { durationSeconds, NO_BUILD_SERVERS, ProcessTreeClock, RUN_MARK_VARIABLE, TEST_TIMES_DIR_VARIABLE, trxTests } from "./times.mjs";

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

/**
 * A command that writes `files` (name to text) to `dir`, and its environment to `dir`/env.json,
 * burns `cpuMs` of processor time, and exits with `code`.
 */
const writing = (dir, files, { cpuMs = 0, code = 0 } = {}) => [
  process.execPath,
  "-e",
  `const fs = require("node:fs"); fs.mkdirSync(${JSON.stringify(dir)}, { recursive: true });
   for (const [name, text] of Object.entries(${JSON.stringify(files)})) fs.writeFileSync(require("node:path").join(${JSON.stringify(dir)}, name), text);
   fs.writeFileSync(require("node:path").join(${JSON.stringify(dir)}, "env.json"), JSON.stringify(process.env));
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
const envOf = (dir) => JSON.parse(readFileSync(join(dir, "env.json"), "utf8"));
const onLinux = existsSync("/proc/self/stat");

test("the .NET check writes each test's time to the folder that the variable names", async () => {
  const [trxDir, timesDir] = [folder(), folder()];
  const command = writing(trxDir, {
    "a.trx": trx(result("Lib.Tests.ParserTests.Parses_a_date", "00:00:00.0400000")),
    "b.trx": trx(result("Lib.Tests.CacheTests.Expires", "00:00:01.2500000")),
  }, { cpuMs: 600 });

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
  assert.ok(suite.seconds >= 0.6, `wall time ${suite.seconds} s`);
  if (onLinux) assert.ok(suite.cpuSeconds >= 0.25, `processor time ${suite.cpuSeconds} s`);
  else assert.equal(suite.cpuSeconds, null);
});

test("while it measures, the .NET check runs with no build servers, whose processor time it could not read", async () => {
  const [trxDir, timesDir] = [folder(), folder()];

  await main(["--check", ".NET tests", "--suite", "dotnet-test", "--trx", trxDir, "--", ...writing(trxDir, {})], { ...process.env, [TEST_TIMES_DIR_VARIABLE]: timesDir });

  const env = envOf(trxDir);
  for (const [name, value] of Object.entries(NO_BUILD_SERVERS)) assert.equal(env[name], value, name);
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
  assert.deepEqual(readdirSync(trxDir).sort(), ["a.trx", "env.json"]);
  // Nor does it change how the .NET check builds.
  for (const name of Object.keys(NO_BUILD_SERVERS)) assert.equal(envOf(trxDir)[name], env[name], name);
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

test("the clock gives the marked processes' last processor times, summed, or the waited children's time, whichever is larger", () => {
  const proc = folder();
  const addProcess = (pid, environ, stat) => {
    mkdirSync(join(proc, pid), { recursive: true });
    writeFileSync(join(proc, pid, "environ"), environ);
    writeFileSync(join(proc, pid, "stat"), stat);
  };
  // pid (comm) state ppid pgrp session tty tpgid flags minflt cminflt majflt cmajflt utime stime cutime cstime priority nice threads itrealvalue starttime …
  const stat = (pid, name, utime, stime) => `${pid} (${name}) S 1 1 1 0 -1 0 0 0 0 0 ${utime} ${stime} 999 999 20 0 1 0 ${pid}00 0\n`;
  const marked = `PATH=/bin\0${RUN_MARK_VARIABLE}=run-1\0`;
  addProcess("10", marked, stat(10, "dotnet", 100, 50));
  addProcess("11", marked, stat(11, "test host (x) y", 300, 0));
  addProcess("12", `${RUN_MARK_VARIABLE}=run-2\0`, stat(12, "other run", 5000, 0));
  addProcess("13", "PATH=/bin\0", stat(13, "other", 5000, 0));
  // This process, which waited for children of 1 s so far.
  addProcess("self", "", stat(1, "node", 0, 0).replace("999 999", "60 40"));
  const clock = new ProcessTreeClock("run-1", { proc, ticksPerSecond: 100 });
  clock.start();

  clock.sample();
  writeFileSync(join(proc, "10", "stat"), stat(10, "dotnet", 200, 50));
  clock.sample();
  // A process that ended keeps the time of its last sample.
  rmSync(join(proc, "11"), { recursive: true });
  clock.sample();

  // A marked process's children's times (999 each) are not counted, since each child is counted itself.
  assert.equal(clock.seconds(), 2.5 + 3);
  // The children this process waited for since the start, when their time is the larger.
  writeFileSync(join(proc, "self", "stat"), stat(1, "node", 0, 0).replace("999 999", "500 300"));
  assert.equal(clock.seconds(), 7);
});

test("each test check of .pre-push-checks.json runs its tests through run.mjs, under its own name", () => {
  const { checks } = JSON.parse(readFileSync(fileURLToPath(new URL("../../.pre-push-checks.json", import.meta.url)), "utf8"));
  const command = (name) => checks.find((check) => check.name === name).command;

  const dotnet = command(".NET tests");
  assert.match(dotnet, /node tools\/test-times\/run\.mjs --check "\.NET tests" --suite dotnet-test --trx "\$trx" -- .*dotnet test .*--logger trx --results-directory "\$trx"/);
  const angular = command("Angular tests");
  assert.match(angular, /^cd Angular && .*node \.\.\/tools\/test-times\/run\.mjs --check "Angular tests" --suite karma --karma -- .*ng test/);
});
