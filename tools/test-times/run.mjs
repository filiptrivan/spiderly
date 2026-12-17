#!/usr/bin/env node
// Runs a check's test command and, when RATCHET_TEST_TIMES_DIR names a folder, writes the time of
// its suite and of each of its tests there (times.mjs gives the file). With the variable unset, it
// only runs the command. It passes the command's output on and exits with its exit code.
//
//   node tools/test-times/run.mjs --check <name> --suite <name> (--trx <folder> | --karma) -- <command> [<argument>…]
//
//   --check <name>   the check's name in .pre-push-checks.json
//   --suite <name>   the test runner; the file is <name>.json
//   --trx <folder>   the command writes TRX files to <folder> (dotnet test --logger trx --results-directory <folder>);
//                    while it measures, the command runs with no build servers (times.mjs NO_BUILD_SERVERS)
//   --karma          the command runs Karma with karma-reporter.cjs, which writes its tests to the file
//                    that run.mjs names in KARMA_TEST_TIMES_FILE
//
// The command runs with no shell.

import { spawn } from "node:child_process";
import { randomUUID } from "node:crypto";
import { mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

import { KARMA_TEST_TIMES_FILE_VARIABLE, karmaFileTests, NO_BUILD_SERVERS, ProcessTreeClock, RUN_MARK_VARIABLE, TEST_TIMES_DIR_VARIABLE, trxFolderTests, writeSuiteTimes } from "./times.mjs";

/** How often, in milliseconds, the processor time of a measured run is sampled. */
const SAMPLE_PERIOD_MS = 250;

const USAGE = "usage: run.mjs --check <name> --suite <name> (--trx <folder> | --karma) -- <command> [<argument>…]";

/** The options and command of `argv`; throws on a wrong one. */
export function parseArguments(argv) {
  const end = argv.indexOf("--");
  if (end === -1 || end === argv.length - 1) throw new Error(USAGE);
  const options = { check: null, suite: null, trx: null, karma: false, command: argv.slice(end + 1) };
  const flags = argv.slice(0, end);
  for (let at = 0; at < flags.length; at++) {
    if (flags[at] === "--karma") options.karma = true;
    else if (["--check", "--suite", "--trx"].includes(flags[at]) && at + 1 < flags.length) options[flags[at].slice(2)] = flags[++at];
    else throw new Error(USAGE);
  }
  if (!options.check || !options.suite || (options.trx === null) === !options.karma) throw new Error(USAGE);
  return options;
}

/** Runs `command` with `env`, its output passed on: its exit code. */
function run(command, env) {
  return new Promise((done) => {
    const child = spawn(command[0], command.slice(1), { env, stdio: "inherit" });
    child.on("error", (error) => {
      process.stderr.write(`test-times: ${command[0]} could not run: ${error.message}\n`);
      done(127);
    });
    child.on("close", (code) => done(code ?? 1));
  });
}

/** Runs the check that `argv` gives with `env`, and writes its times when `env` names a folder: the command's exit code. */
export async function main(argv, env = process.env) {
  let options;
  try {
    options = parseArguments(argv);
  } catch (error) {
    process.stderr.write(`test-times: ${error.message}\n`);
    return 2;
  }
  if (!env[TEST_TIMES_DIR_VARIABLE]) return run(options.command, env);

  const scratch = options.karma ? mkdtempSync(join(tmpdir(), "test-times-")) : null;
  const karmaFile = scratch && join(scratch, "tests.json");
  const mark = randomUUID();
  const clock = new ProcessTreeClock(mark);
  const sampling = clock.available ? setInterval(() => clock.sample(), SAMPLE_PERIOD_MS) : null;
  if (sampling) clock.start();
  try {
    const runnerEnv = karmaFile ? { [KARMA_TEST_TIMES_FILE_VARIABLE]: karmaFile } : NO_BUILD_SERVERS;
    const started = performance.now();
    const code = await run(options.command, { ...env, ...runnerEnv, [RUN_MARK_VARIABLE]: mark });
    const seconds = (performance.now() - started) / 1000;
    const tests = karmaFile ? karmaFileTests(karmaFile) : trxFolderTests(options.trx);
    writeSuiteTimes({ check: options.check, suite: options.suite, seconds, cpuSeconds: sampling ? clock.seconds() : null, tests }, env);
    return code;
  } finally {
    clearInterval(sampling);
    if (scratch) rmSync(scratch, { recursive: true, force: true });
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) process.exitCode = await main(process.argv.slice(2));
