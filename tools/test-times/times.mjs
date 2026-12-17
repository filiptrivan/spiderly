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
//   starts, or null where the system does not give it (off Linux). ProcessTreeClock reads it.
//   A process that a run reuses from an earlier one is not in it. A reused MSBuild node is such a
//   process, and it runs the test hosts, so run.mjs turns the build servers off while it measures
//   a .NET check (NO_BUILD_SERVERS). With the variable unset, the check keeps its build servers.
// - A test with no file gives `id`, its full name. A .NET test's id holds the arguments of its
//   theory row, and rows that still share one name are summed into one entry.
// - `files` gives the time of each test file, for a runner that knows the file of its tests.
//   Neither runner here does, so it is empty.
//
// With the variable unset, nothing is written.

import { spawnSync } from "node:child_process";
import { existsSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { join } from "node:path";

/** The environment variable that names the folder of the times. */
export const TEST_TIMES_DIR_VARIABLE = "RATCHET_TEST_TIMES_DIR";

/** The environment variable that names the file the Karma reporter writes its tests to: karma-reporter.cjs's, since karma.conf is CommonJS. */
export const { KARMA_TEST_TIMES_FILE_VARIABLE } = createRequire(import.meta.url)("./karma-reporter.cjs");

/**
 * The environment that keeps a .NET run's build servers from outliving it: no reused MSBuild node,
 * no MSBuild server and no shared compiler, as `dotnet test --disable-build-servers` gives.
 */
export const NO_BUILD_SERVERS = { MSBUILDDISABLENODEREUSE: "1", DOTNET_CLI_USE_MSBUILD_SERVER: "0", UseSharedCompilation: "false" };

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

/** The environment variable whose value marks each process of one measured run. */
export const RUN_MARK_VARIABLE = "TEST_TIMES_RUN";

/**
 * The processor time of the processes of a run, read from Linux's `/proc` in two ways. Each way
 * can only miss time, so `seconds()` gives the larger of the two.
 *
 * - Marked processes: each process carries `RUN_MARK_VARIABLE=<mark>` in its environment, which it
 *   inherits from the command run.mjs starts. Each `sample()` keeps each marked process's own
 *   processor time (`utime` and `stime`), and they are summed. It misses the time a process spends
 *   after its last sample, a process shorter than one period, and a process that does not keep its
 *   environment (Chrome's).
 * - Waited children: the processor time of the children this process waited for (`cutime` and
 *   `cstime` of its own stat), since `start()`. It misses a process whose parent does not wait for
 *   it: an MSBuild node runs the test hosts, and the CLI does not wait for the node.
 *
 * Measured on 2026-12-17: the .NET check, whose tests' own times summed to 400 to 460 s, gave
 * 373 to 399 s marked and 17 to 51 s waited; the Angular check gave 29 s marked and 100 s waited.
 */
export class ProcessTreeClock {
  #proc;
  #needle;
  #ticksPerSecond;
  #seconds = new Map();
  #waitedAtStart = 0;

  constructor(mark, { proc = "/proc", ticksPerSecond = clockTicks() } = {}) {
    this.#proc = proc;
    this.#needle = Buffer.from(`${RUN_MARK_VARIABLE}=${mark}\0`);
    this.#ticksPerSecond = ticksPerSecond;
  }

  /** The fields of the stat file of `pid`, from its state on: the name, in parentheses, may hold spaces, so they are counted after its last ")". */
  #statOf(pid) {
    const text = readFileSync(join(this.#proc, pid, "stat"), "utf8");
    return text.slice(text.lastIndexOf(")") + 2).split(" ");
  }

  /** The processor seconds of the children this process waited for: fields 16 and 17 of its stat (cutime, cstime), the 14th and 15th after the name. */
  #waited() {
    const fields = this.#statOf("self");
    return (Number(fields[13]) + Number(fields[14])) / this.#ticksPerSecond;
  }

  /** Starts the count of the waited children's time. */
  start() {
    this.#waitedAtStart = this.#waited();
  }

  /** Whether this system has a `/proc` to read. */
  get available() {
    return existsSync(join(this.#proc, "self", "stat"));
  }

  /** Keeps the processor time of each marked process alive now. */
  sample() {
    for (const pid of readdirSync(this.#proc).filter((name) => /^\d+$/.test(name))) {
      try {
        if (!readFileSync(join(this.#proc, pid, "environ")).includes(this.#needle)) continue;
        const fields = this.#statOf(pid);
        // Fields 14, 15 and 22 of the file (utime, stime, starttime) are the 12th, 13th and 20th after the name.
        this.#seconds.set(`${pid}@${fields[19]}`, (Number(fields[11]) + Number(fields[12])) / this.#ticksPerSecond);
      } catch {
        // The process ended, or belongs to another account.
      }
    }
  }

  /** The processor seconds of the run: the marked processes' sum, or the waited children's time since `start()`, whichever is larger. */
  seconds() {
    let marked = 0;
    for (const seconds of this.#seconds.values()) marked += seconds;
    return Math.max(marked, this.#waited() - this.#waitedAtStart);
  }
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
