// The CLI test's command, made red on purpose: a tree whose `prepare` failed gives a red `run` that
// prints the failed step as a Failing item. So a change that breaks `spiderly init` is that change's
// red in the Merge queue, with an item the queue compares with the Base branch tip's.
//
//   node --test tools/cli-test/cli-test.test.mjs

import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

const CLI = fileURLToPath(new URL("./cli-test.mjs", import.meta.url));
const ROOT = join(dirname(CLI), "../..");

const git = (...args) => spawnSync("git", args, { cwd: ROOT, encoding: "utf8" }).stdout.trim();

// A working tree that differs from its commit has no saved state: `run` would prepare it for real.
const dirty = git("status", "--porcelain", "--untracked-files=no") !== "";

test("a tree whose prepare failed at spiderly init runs red, naming that step as a Failing item", { skip: dirty && "the working tree differs from its commit" }, () => {
  const states = mkdtempSync(join(tmpdir(), "cli-test-"));
  try {
    const state = join(states, git("rev-parse", "HEAD^{tree}"));
    mkdirSync(state);
    writeFileSync(join(state, "prepare.json"), JSON.stringify({ ports: { postgres: 1, verdaccio: 2 }, failed: { step: "spiderly init", tail: "error CS0246: INotifier" } }));

    const ran = spawnSync(process.execPath, [CLI, "run"], { cwd: ROOT, encoding: "utf8", env: { ...process.env, SPIDERLY_CLI_TEST_DIR: states } });

    assert.equal(ran.status, 1);
    assert.ok(
      ran.stdout.split("\n").includes('::failing-item::{"kind":"check","name":"Test CLI Generated Application: spiderly init","message":"error CS0246: INotifier"}'),
      ran.stdout + ran.stderr,
    );
  } finally {
    rmSync(states, { recursive: true, force: true });
  }
});
