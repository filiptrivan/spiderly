// The checks this repo's .pre-push-checks.json runs at the Merge command's hand-over, as ci-workflows' moment function gives
// them, and the specs checks.sh hands Karma. The moment function comes from $CI_WORKFLOWS, which the
// Merge queue gives, else from the ci-workflows clone beside the umbrella; with neither, those tests skip.
//   node --test tools/hand-over/*.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import { chmodSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const REPO = fileURLToPath(new URL("../../", import.meta.url));
const CHECKS = join(REPO, "tools/hand-over/checks.sh");
const MANIFEST = JSON.parse(readFileSync(join(REPO, ".pre-push-checks.json"), "utf8"));
const MOMENTS = join(process.env.CI_WORKFLOWS ?? join(REPO, "../ci-workflows"), "check-moments/check-moments.mjs");
const noMoments = !existsSync(MOMENTS) && `no ci-workflows at ${MOMENTS}`;

const handOver = async (paths) => (await import(pathToFileURL(MOMENTS).href)).checksAt(MANIFEST, "hand-over", paths).map(({ name }) => name);

test("a .NET change is handed over after the Release build, the tests that name its types and the size cap", { skip: noMoments }, async () => {
  assert.deepEqual(await handOver(["Spiderly.Shared/Attributes/UIControlAttribute.cs"]), [".NET build", ".NET tests of the change", "size cap"]);
});

test("an Angular change is handed over after the TypeScript check, the specs of its files and the size cap", { skip: noMoments }, async () => {
  assert.deepEqual(await handOver(["Angular/projects/spiderly/src/lib/controls/spiderly-textbox/spiderly-textbox.component.ts"]), ["Angular types", "Angular specs of the change", "size cap"]);
});

test("no hand-over row but the size cap and these tests runs at a commit or a push", { skip: noMoments }, async () => {
  const { checksAt } = await import(pathToFileURL(MOMENTS).href);
  const own = ["size cap", "hand-over tests", ".NET tests", "Angular tests"];
  for (const moment of ["factory-commit", "commit", "push"]) {
    const names = checksAt(MANIFEST, moment, ["Spiderly.Shared/A.cs", "Angular/projects/spiderly/src/a.ts", "tools/hand-over/checks.sh"]).map(({ name }) => name);
    assert.deepEqual(names.filter((name) => !own.includes(name)), [], moment);
  }
});

/** A repo with three library files and their specs on master, then a change of `changed`: the repo and its base. */
function repoWith(changed) {
  const dir = mkdtempSync(join(tmpdir(), "hand-over-"));
  const git = (...args) => execFileSync("git", ["-c", "user.name=t", "-c", "user.email=t@t", ...args], { cwd: dir, encoding: "utf8" }).trim();
  const write = (files) => Object.entries(files).forEach(([path, text]) => {
    mkdirSync(dirname(join(dir, path)), { recursive: true });
    writeFileSync(join(dir, path), text);
  });
  const src = "Angular/projects/spiderly/src/lib";
  write({
    "Angular/node_modules/.bin/ng": "#!/bin/sh\n",
    "Angular/node_modules/.bin/tsc": "#!/bin/sh\n",
    [`${src}/money.pipe.ts`]: "export class MoneyPipe {}\n",
    [`${src}/money.pipe.spec.ts`]: "import { MoneyPipe } from './money.pipe';\n",
    [`${src}/table/table.component.ts`]: "import { MoneyPipe } from '../money.pipe';\n",
    [`${src}/table/table.component.spec.ts`]: "import { TableComponent } from './table.component';\n",
    [`${src}/money.pipe.helper.ts`]: "export const x = 1;\n",
  });
  for (const tool of ["ng", "tsc"]) chmodSync(join(dir, "Angular/node_modules/.bin", tool), 0o755);
  writeFileSync(join(dir, ".gitignore"), "node_modules/\n");
  git("init", "--quiet", "--initial-branch=main");
  git("add", ".");
  git("commit", "--quiet", "-m", "base");
  const base = git("rev-parse", "HEAD");
  write(Object.fromEntries(changed.map((path) => [`${src}/${path}`, `${readFileSync(join(dir, src, path), "utf8")}// changed\n`])));
  git("commit", "--quiet", "-am", "the change");
  return { dir, base };
}

/** checks.sh angular-specs in `dir`, its Karma a stub that prints its arguments: the run. */
function runAngularSpecs(dir, base) {
  const ciWorkflows = join(dir, ".ci-workflows");
  mkdirSync(join(ciWorkflows, "failing-items"), { recursive: true });
  writeFileSync(join(ciWorkflows, "failing-items/run.mjs"), 'const a = process.argv.slice(2); console.log(a.slice(a.indexOf("--") + 1).join(" "));\n');
  const bin = join(dir, ".bin");
  mkdirSync(bin);
  writeFileSync(join(bin, "npx"), "#!/bin/sh\necho npx \"$@\"\n");
  chmodSync(join(bin, "npx"), 0o755);
  const run = spawnSync("bash", [CHECKS, "angular-specs"], { cwd: dir, encoding: "utf8", env: { ...process.env, PATH: `${bin}:${process.env.PATH}`, HAND_OVER_BASE: base, CI_WORKFLOWS: ciWorkflows } });
  rmSync(dir, { recursive: true, force: true });
  return run;
}

/** What checks.sh angular-specs printed, green. */
function angularSpecs(dir, base) {
  const run = runAngularSpecs(dir, base);
  assert.equal(run.status, 0, run.stderr);
  return run.stdout;
}

test("Karma runs each spec the change changes or that imports a changed file by name, and no other", () => {
  const { dir, base } = repoWith(["money.pipe.ts"]);

  assert.equal(angularSpecs(dir, base), "npx --no-install ng test spiderly --watch=false --browsers=ChromeHeadlessNoSandbox --include=projects/spiderly/src/lib/money.pipe.spec.ts\n");
});

test("a change that no spec names runs no Karma", () => {
  const { dir, base } = repoWith(["money.pipe.helper.ts"]);

  assert.match(angularSpecs(dir, base), /^hand-over: no Angular spec is the change's or imports a file of it, so Karma runs none$/m);
});

test("checks.sh names its checks on a wrong one: exit 2", () => {
  const run = spawnSync("bash", [CHECKS, "lint"], { encoding: "utf8" });

  assert.equal(run.status, 2);
  assert.match(run.stderr, /dotnet-build \| dotnet-tests \| angular-types \| angular-specs/);
});

test("with no Angular packages, a check gives no verdict (exit 127) and installs nothing", () => {
  const { dir, base } = repoWith(["money.pipe.ts"]);
  rmSync(join(dir, "Angular/node_modules"), { recursive: true });

  const run = runAngularSpecs(dir, base);

  assert.equal(run.status, 127, run.stdout + run.stderr);
  assert.match(run.stdout, /run npm ci in Angular/);
});
