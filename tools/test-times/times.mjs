// The time of each test of a check, kept for a tool that tracks how long the tests take.
//
// When the environment variable TEST_TIMES_DIR_VARIABLE names a folder, a check run through
// run.mjs writes one file to it for its suite, `<suite>.json`:
//
//   { "check": ".NET tests", "suite": "dotnet-test", "seconds": 412.3, "cpuSeconds": 731.0,
//     "tests": [{ "id": "...", "seconds": 0.4 }], "files": [] }
//
// - `check` is the check's name in `.pre-push-checks.json`, and `suite` is its test runner.
// - `seconds` is the runner's wall time. `cpuSeconds` is the processor time of the processes it
//   starts and waits for, or null where the system does not give it (off Linux). A process that
//   outlives the run is not in it. A reused MSBuild node is such a process, and it runs the test
//   hosts, so the .NET check runs `dotnet test --disable-build-servers`: measured on 2026-12-17,
//   its processor time was 30 s with reused nodes and 157 s without them, for the same tests.
// - A test with no file gives `id`, its full name. A .NET test's id holds the arguments of its
//   theory row, and rows that still share one name are summed into one entry.
// - `files` gives the time of each test file, for a runner that knows the file of its tests.
//   Neither runner here does, so it is empty.
//
// With the variable unset, nothing is written.

import { spawnSync } from "node:child_process";
import { existsSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";

/** The environment variable that names the folder of the times. */
export const TEST_TIMES_DIR_VARIABLE = "RATCHET_TEST_TIMES_DIR";

/** The environment variable that names the file the Karma reporter (karma-reporter.cjs) writes its tests to. */
export const KARMA_TESTS_FILE_VARIABLE = "KARMA_TEST_TIMES_FILE";

const XML_ENTITIES = { quot: '"', amp: "&", lt: "<", gt: ">", apos: "'" };

const unescapeXml = (text) =>
  text.replace(/&(?:#x([0-9a-f]+)|#(\d+)|(\w+));/gi, (whole, hex, decimal, name) =>
    hex ? String.fromCodePoint(parseInt(hex, 16)) : decimal ? String.fromCodePoint(Number(decimal)) : (XML_ENTITIES[name] ?? whole),
  );

const attribute = (tag, name) => {
  const value = new RegExp(`\\s${name}="([^"]*)"`).exec(tag)?.[1];
  return value === undefined ? null : unescapeXml(value);
};

/** A TRX duration, `[d.]hh:mm:ss[.fffffff]`, in seconds, or null for another text. */
export function durationSeconds(text) {
  const match = /^(?:(\d+)\.)?(\d+):(\d+):(\d+(?:\.\d+)?)$/.exec(text ?? "");
  if (!match) return null;
  const [, days = "0", hours, minutes, seconds] = match;
  return ((Number(days) * 24 + Number(hours)) * 60 + Number(minutes)) * 60 + Number(seconds);
}

/**
 * `{ id, seconds }` of each test of `entries` (`{ id, seconds }` each), in their first order: the
 * entries of one id summed into one, so no time is lost.
 */
export function summedById(entries) {
  const byId = new Map();
  for (const { id, seconds } of entries) byId.set(id, (byId.get(id) ?? 0) + seconds);
  return [...byId].map(([id, seconds]) => ({ id, seconds: Math.round(seconds * 1e6) / 1e6 }));
}

/**
 * The tests of a TRX file's text: `{ id, seconds }` each, `id` the result's `testName` (an xUnit
 * theory row's name holds its arguments). A result with no duration, a test that did not run, is
 * left out.
 */
export function trxTests(xml) {
  const entries = [];
  for (const [tag] of xml.matchAll(/<UnitTestResult\s[^>]*>/g)) {
    const id = attribute(tag, "testName");
    const seconds = durationSeconds(attribute(tag, "duration"));
    if (id !== null && seconds !== null) entries.push({ id, seconds });
  }
  return entries;
}

/** The tests of every `.trx` file in `dir`, summed by id (summedById), or none when `dir` does not exist. */
export function trxFolderTests(dir) {
  if (!existsSync(dir)) return [];
  const names = readdirSync(dir).filter((name) => name.endsWith(".trx")).sort();
  return summedById(names.flatMap((name) => trxTests(readFileSync(join(dir, name), "utf8"))));
}

/** The tests the Karma reporter wrote to `file`, summed by id, or none when it wrote no file. */
export function karmaFileTests(file) {
  if (!existsSync(file)) return [];
  return summedById(JSON.parse(readFileSync(file, "utf8")).tests ?? []);
}

/**
 * The processor seconds of the children this process waited for, from Linux's `/proc/self/stat`
 * (`cutime` and `cstime`, in clock ticks), or null where the system has no such file.
 */
export function childrenCpuSeconds({ stat = "/proc/self/stat", ticksPerSecond = clockTicks() } = {}) {
  if (!existsSync(stat)) return null;
  // The process's name, in parentheses, may hold spaces, so the fields are counted after its last ")".
  const text = readFileSync(stat, "utf8");
  const fields = text.slice(text.lastIndexOf(")") + 2).split(" ");
  // Fields 16 and 17 of the file (cutime, cstime) are the 14th and 15th after the name.
  return (Number(fields[13]) + Number(fields[14])) / ticksPerSecond;
}

let ticks;
/** The system's clock ticks per second (`getconf CLK_TCK`), 100 where it does not say. */
function clockTicks() {
  ticks ??= Number(spawnSync("getconf", ["CLK_TCK"], { encoding: "utf8" }).stdout?.trim()) || 100;
  return ticks;
}

/** The text `{ check, suite, seconds, cpuSeconds, tests, files }` of a suite's file. */
export function suiteRecord({ check, suite, seconds, cpuSeconds, tests, files = [] }) {
  const round = (value) => (value === null ? null : Math.round(value * 1000) / 1000);
  return { check, suite, seconds: round(seconds), cpuSeconds: round(cpuSeconds), tests, files };
}

/**
 * `record` (suiteRecord's fields) written as `<suite>.json` to the folder that `env` names
 * (TEST_TIMES_DIR_VARIABLE): its path, or null with nothing written when the variable is unset.
 */
export function writeSuiteTimes(record, env = process.env) {
  const dir = env[TEST_TIMES_DIR_VARIABLE];
  if (!dir) return null;
  mkdirSync(dir, { recursive: true });
  const path = join(dir, `${record.suite}.json`);
  writeFileSync(path, `${JSON.stringify(suiteRecord(record))}\n`);
  return path;
}
