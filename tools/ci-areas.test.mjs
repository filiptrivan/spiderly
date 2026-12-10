// The path filters of ci-areas.mjs, and the two places that follow them: CI's jobs
// (.github/workflows/ci.yml) and the Merge queue's Pre-push checks (.pre-push-checks.json `reaches`).

import { strict as assert } from "node:assert";
import { execFileSync } from "node:child_process";
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { after, test } from "node:test";
import { fileURLToPath } from "node:url";

import { areasOf, dueAreas } from "./ci-areas.mjs";

const root = fileURLToPath(new URL("..", import.meta.url));

// A change of each kind, as its paths.
const SITE_ONLY = ["website/content/docs/getting-started.mdx", "website/src/lib/reference-table-data.ts"];
const DOTNET_ONLY = ["Spiderly.Shared/Helpers/Helper.cs", "Spiderly.Shared.Tests/HelperTests.cs"];
const ANGULAR_ONLY = ["Angular/projects/spiderly/src/lib/controls/index.ts"];
const METADATA = ["framework-metadata.json"];

test("a website/-only change reaches the site alone", () => {
  assert.deepEqual(areasOf(SITE_ONLY), { framework: false, website: true });
});

test("a .NET-only or Angular-only change reaches the framework alone", () => {
  assert.deepEqual(areasOf(DOTNET_ONLY), { framework: true, website: false });
  assert.deepEqual(areasOf(ANGULAR_ONLY), { framework: true, website: false });
});

test("a framework metadata change reaches both", () => {
  assert.deepEqual(areasOf(METADATA), { framework: true, website: true });
});

// A repo of two commits, for the areas git names from a change.
const repo = mkdtempSync(join(tmpdir(), "ci-areas-repo-"));
after(() => rmSync(repo, { recursive: true, force: true }));
const git = (...args) => execFileSync("git", args, { cwd: repo, encoding: "utf8" }).trim();
function commit(path) {
  mkdirSync(join(repo, path, ".."), { recursive: true });
  writeFileSync(join(repo, path), `${path}\n`);
  git("add", "-A");
  git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", path);
  return git("rev-parse", "HEAD");
}
git("init", "-q");
const before = commit(SITE_ONLY[0]);
const tip = commit(DOTNET_ONLY[0]);

test("git names the change's paths, and the areas follow them", () => {
  assert.deepEqual(dueAreas(before, tip, repo), { framework: true, website: false });
});

test("a first push, a base the clone lacks, or no base reaches every area", () => {
  for (const base of ["0".repeat(40), "1".repeat(40), undefined]) {
    assert.deepEqual(dueAreas(base, tip, repo), { framework: true, website: true }, String(base));
  }
});

// Each Pre-push check of an area, by its name in .pre-push-checks.json.
const CHECKS_OF = { framework: [".NET tests", "Angular tests"], website: ["docs site"] };

test("the Pre-push checks reach the same paths as the areas", () => {
  const { checks } = JSON.parse(readFileSync(join(root, ".pre-push-checks.json"), "utf8"));
  for (const [area, names] of Object.entries(CHECKS_OF)) {
    for (const name of names) {
      const { reaches } = checks.find((check) => check.name === name);
      const due = (paths) => paths.some((path) => reaches.some((pattern) => new RegExp(pattern).test(path)));
      for (const paths of [SITE_ONLY, DOTNET_ONLY, ANGULAR_ONLY, METADATA]) {
        assert.equal(due(paths), areasOf(paths)[area], `${name} on ${paths.join(", ")}`);
      }
    }
  }
});

/**
 * ci.yml as it takes effect: with .afk/workflows/ci.yml.patch applied when one waits there (a
 * workflow edit carried as a patch until the Merge queue applies it).
 */
function effectiveCi() {
  const patch = join(root, ".afk/workflows/ci.yml.patch");
  if (!existsSync(patch)) return readFileSync(join(root, ".github/workflows/ci.yml"), "utf8");
  const scratch = mkdtempSync(join(tmpdir(), "ci-areas-"));
  try {
    execFileSync("git", ["init", "-q"], { cwd: scratch });
    cpSync(join(root, ".github/workflows"), join(scratch, ".github/workflows"), { recursive: true });
    execFileSync("git", ["apply", patch], { cwd: scratch, stdio: "pipe" });
    return readFileSync(join(scratch, ".github/workflows/ci.yml"), "utf8");
  } finally {
    rmSync(scratch, { recursive: true, force: true });
  }
}

/** The lines of job `id` in the workflow `text`. */
function jobLines(text, id) {
  const lines = text.split("\n");
  const start = lines.indexOf(`  ${id}:`);
  assert.ok(start >= 0, `ci.yml has a job ${id}`);
  const end = lines.findIndex((line, at) => at > start && /^  \S/.test(line));
  return lines.slice(start + 1, end < 0 ? undefined : end);
}

/** The `if:` of job `id`, or undefined. */
const ifOf = (text, id) => jobLines(text, id).find((line) => /^    if:/.test(line));

test("each CI job of an area runs only when the change reaches it", () => {
  const ci = effectiveCi();
  for (const id of ["unit-test", "angular-unit-test"]) {
    assert.match(ifOf(ci, id) ?? "", /needs\.changes\.outputs\.framework == 'true'/, id);
  }
  assert.match(ifOf(ci, "website") ?? "", /needs\.changes\.outputs\.website == 'true'/, "website");
  // The integration test needs the .NET job, so a skipped one skips it too.
  assert.ok(jobLines(ci, "integration-test").some((line) => /^    needs: unit-test$/.test(line)), "integration-test needs unit-test");
});
