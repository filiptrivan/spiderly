#!/usr/bin/env node
// The Pre-push check "Test CLI Generated Application": `spiderly init` makes an app from this tree's
// packages, the CLI adds entities to it, and Playwright tests the built app against Postgres. Until
// 2026-12 it ran only in a hosted job after the push. It now runs in the Merge queue,
// whose Check runner cuts the network before its checks run (umbrella ADR 0320 decision 3). So the
// test has two parts:
//
//   node tools/cli-test/cli-test.mjs prepare   every step that downloads, as `.pre-push-checks.json`'s
//                                              `installs` runs it, with the network
//   node tools/cli-test/cli-test.mjs run       the check: the steps that need no network
//
// `prepare` starts Postgres and Verdaccio in containers (the images of tests/test-images.json),
// packs the NuGet packages and the CLI, builds the Angular library and publishes it to Verdaccio, and
// runs `spiderly init`, which restores the app's NuGet and npm packages. Then it fetches Playwright's
// Chromium and `serve`, and keeps a copy of the new app. A step of it that fails is no fault of the
// network: `prepare` records it and exits 0, and `run` reports it as a Failing item. So a change that
// breaks `spiderly init` is the change's red, not an Environment fault that holds the whole queue.
//
// `run` starts from that copy each time, so a second run of one tree (a red check's rerun) starts
// clean. It adds the entities and the fixtures (tests/e2e-fixtures/setup.sh), builds the backend,
// migrates the database, builds the frontend and runs Playwright. Where no `prepare` of this tree
// ran, `run` runs it first, so a run outside the queue needs nothing else.
//
// `prepare` skips its work when the change reaches none of the check's paths (its `reaches` in
// `.pre-push-checks.json`), since the queue then does not run the check. The change is what HEAD
// holds past origin/main. A tree equal to origin/main, as the nightly run of the tip, always prepares.
//
// Its state is in `$SPIDERLY_CLI_TEST_DIR` (by default spiderly-cli-test in the temp folder), in one
// folder for each tree. Its containers are named `spiderly-cli-test-*`, so one machine runs one at a time.

import { spawn, spawnSync } from "node:child_process";
import { cpSync, existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { createServer } from "node:net";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

import { CHECK, itemLine, playwrightItems, reachedBy, stepItem, tailOf } from "./items.mjs";

const ROOT = join(dirname(fileURLToPath(import.meta.url)), "../..");

/** The one version of the NuGet packages, the CLI and the npm package, since `spiderly init` writes the CLI's own version into the app for both. */
const VERSION = "0.0.0-ci";
const APP_NAME = "TestApp";
const APP_FOLDER = "test-app";
const DATABASE = "testapp";
const POSTGRES = "spiderly-cli-test-postgres";
const VERDACCIO = "spiderly-cli-test-verdaccio";

/** The `serve` that the Playwright config's web server starts the frontend with. */
const SERVE = "serve@14.2.6";

const USAGE = "usage: cli-test.mjs prepare|run";

/** `git` in this repo: its output, or null when it failed. */
function git(...args) {
  const ran = spawnSync("git", args, { cwd: ROOT, encoding: "utf8" });
  return ran.status === 0 ? ran.stdout.trim() : null;
}

/** The tree's key: its commit's tree, or null when the working tree differs from it. */
function treeKey() {
  if (git("status", "--porcelain", "--untracked-files=no") !== "") return null;
  return git("rev-parse", "HEAD^{tree}");
}

/** The folder that keeps the state of the tree `key`. */
const stateDirOf = (key) => join(process.env.SPIDERLY_CLI_TEST_DIR ?? join(tmpdir(), "spiderly-cli-test"), key ?? "working-tree");

/** The paths HEAD changes past origin/main, or null when it changes none or there is no origin/main. */
function changedPaths() {
  const base = git("merge-base", "origin/main", "HEAD");
  if (!base || base === git("rev-parse", "HEAD")) return null;
  return (git("diff", "--name-only", base, "HEAD") ?? "").split("\n").filter(Boolean);
}

/** This check's `reaches`, from `.pre-push-checks.json`. */
function reaches() {
  const manifest = JSON.parse(readFileSync(join(ROOT, ".pre-push-checks.json"), "utf8"));
  return manifest.checks.find(({ name }) => name === CHECK)?.reaches;
}

/**
 * The bash `script` in `cwd`, with `env` added: `{ ok, output }`. Its output also goes to this
 * process's, as it comes.
 */
function bash(script, { cwd = ROOT, env = {} } = {}) {
  return new Promise((done) => {
    const child = spawn("bash", ["-c", `set -euo pipefail\n${script}`], { cwd, env: { ...process.env, ...env }, stdio: ["ignore", "pipe", "pipe"] });
    let output = "";
    const keep = (chunk) => {
      process.stdout.write(chunk);
      output = (output + chunk).slice(-200_000);
    };
    child.stdout.on("data", keep);
    child.stderr.on("data", keep);
    child.on("close", (code) => done({ ok: code === 0, output }));
    child.on("error", (error) => done({ ok: false, output: error.message }));
  });
}

/** A TCP port no one listens on now. */
function freePort() {
  return new Promise((done, failed) => {
    const server = createServer();
    server.on("error", failed);
    server.listen(0, "127.0.0.1", () => {
      const { port } = server.address();
      server.close(() => done(port));
    });
  });
}

/** The image that tests/test-images.json names `name`. */
const imageOf = (name) => JSON.parse(readFileSync(join(ROOT, "tests/test-images.json"), "utf8"))[name];

/** The bash that waits up to `seconds` for `test` to pass, then fails naming `what`. */
const waitFor = (test, what, seconds = 60) => `for _ in $(seq ${seconds * 2}); do if ${test}; then exit 0; fi; sleep 0.5; done; echo "${what} did not answer in ${seconds} s"; exit 1`;

const postgresReady = `docker exec ${POSTGRES} pg_isready -U postgres -h 127.0.0.1 >/dev/null 2>&1`;

/** The connection string of the app's database on `port`. */
const connectionString = (port) => `Host=127.0.0.1;Port=${port};Database=${DATABASE};Username=postgres;Password=postgres`;

/** Verdaccio's config: this tree's `spiderly` published to it, every other package from npm. */
const VERDACCIO_CONFIG = `storage: /verdaccio/storage/data
uplinks:
  npmjs:
    url: https://registry.npmjs.org/
packages:
  'spiderly':
    access: $all
    publish: $anonymous
  '@*/*':
    access: $all
    proxy: npmjs
  '**':
    access: $all
    proxy: npmjs
log: { type: stdout, format: pretty, level: warn }
`;

/**
 * The steps of `prepare`, in order, for the state folder `dir` and the ports `ports`: each `{ name,
 * script, cwd?, env? }`. `npmrc` sends npm to Verdaccio.
 */
function prepareSteps(dir, ports) {
  const npmrc = join(dir, "npmrc");
  const toVerdaccio = { npm_config_userconfig: npmrc };
  const apps = join(dir, "apps");
  const frontend = join(apps, APP_FOLDER, "Frontend");
  return [
    {
      name: "start Postgres and Verdaccio",
      script: [
        `docker rm -f ${POSTGRES} ${VERDACCIO} >/dev/null 2>&1 || true`,
        `docker run -d --name ${POSTGRES} -p 127.0.0.1:${ports.postgres}:5432 -e POSTGRES_PASSWORD=postgres '${imageOf("postgres")}' >/dev/null`,
        `docker run -d --name ${VERDACCIO} -p 127.0.0.1:${ports.verdaccio}:4873 -v '${join(dir, "verdaccio.yaml")}:/verdaccio/conf/config.yaml:ro' '${imageOf("verdaccio")}' >/dev/null`,
        `(${waitFor(postgresReady, "Postgres")})`,
        `(${waitFor(`curl -sf http://127.0.0.1:${ports.verdaccio}/-/ping >/dev/null`, "Verdaccio")})`,
      ].join("\n"),
    },
    // The build first: a pack alone builds the projects at once and fails NU5026, a file to pack not
    // found (measured 2026-12-22). --no-build breaks the SourceGenerators package: its analyzer DLLs
    // go in only during a build.
    { name: "pack the NuGet packages", script: `dotnet build -c Release\ndotnet pack -c Release -o '${join(dir, "nupkg")}'`, env: { MinVerVersionOverride: VERSION } },
    { name: "install the Spiderly CLI", script: `dotnet tool install Spiderly.CLI --tool-path '${join(dir, "tools")}' --add-source '${join(dir, "nupkg")}' --version ${VERSION}` },
    { name: "build the Angular library", cwd: join(ROOT, "Angular"), script: "if [ ! -x node_modules/.bin/ng ]; then npm ci; fi\nnpm run build -- spiderly --configuration production" },
    {
      name: "publish the npm package to Verdaccio",
      cwd: join(ROOT, "Angular/dist/spiderly"),
      script: `npm version ${VERSION} --no-git-tag-version --allow-same-version\nnpm publish --tag latest`,
      env: toVerdaccio,
    },
    {
      name: "spiderly init",
      cwd: apps,
      // Each build of this tree has the one version VERSION, so NuGet's folder may hold an older
      // tree's build under it, which a restore would take: it goes first.
      script: `packages="$(dotnet nuget locals global-packages --list | sed 's/^global-packages: //')"\nrm -rf "$packages"/spiderly.*/${VERSION}\n'${join(dir, "tools/spiderly")}' init --name ${APP_NAME} --db postgresql --db-connection-string '${connectionString(ports.postgres)}'`,
      env: toVerdaccio,
    },
    // Playwright's own system libraries are the machine's: the Session sandbox image installs them.
    { name: "install Playwright's Chromium", cwd: frontend, script: "npx playwright install chromium" },
    // From npm itself, as the run's web server fetches it.
    { name: `fetch ${SERVE}`, cwd: frontend, script: `npx -y ${SERVE} --version` },
  ];
}

/** `prepare`: the steps that download, for this tree, unless its state is there already. Exits 0 unless its own work breaks. */
async function prepare({ always = false } = {}) {
  const key = treeKey();
  const dir = stateDirOf(key);
  if (key && existsSync(join(dir, "prepare.json"))) return console.log(`cli-test: this tree is prepared already, in ${dir}`);
  const changed = always ? null : changedPaths();
  if (changed && !reachedBy(reaches(), changed)) return console.log(`cli-test: no path this change holds reaches "${CHECK}", so nothing is prepared`);

  // One tree's state at a time, since its containers are one machine's.
  rmSync(dirname(dir), { recursive: true, force: true });
  mkdirSync(join(dir, "apps"), { recursive: true });
  const ports = { postgres: await freePort(), verdaccio: await freePort() };
  writeFileSync(join(dir, "verdaccio.yaml"), VERDACCIO_CONFIG, { mode: 0o644 });
  // The new app's restore finds this tree's NuGet packages here: NuGet reads the NuGet.config of each folder above the app.
  writeFileSync(join(dir, "apps/NuGet.config"), `<?xml version="1.0" encoding="utf-8"?>\n<configuration>\n  <packageSources>\n    <add key="local-spiderly" value="${join(dir, "nupkg")}" />\n  </packageSources>\n</configuration>\n`);
  writeFileSync(join(dir, "npmrc"), `registry=http://127.0.0.1:${ports.verdaccio}/\n//127.0.0.1:${ports.verdaccio}/:_authToken=fake-token\n`);

  let failed = null;
  for (const { name, script, cwd, env } of prepareSteps(dir, ports)) {
    console.log(`cli-test: ${name}`);
    const ran = await bash(script, { cwd, env });
    if (!ran.ok) {
      failed = { step: name, tail: tailOf(ran.output) };
      break;
    }
  }
  if (!failed) cpSync(join(dir, "apps", APP_FOLDER), join(dir, "pristine", APP_FOLDER), { recursive: true, verbatimSymlinks: true });
  await bash(`docker rm -f ${VERDACCIO} >/dev/null 2>&1 || true`);
  writeFileSync(join(dir, "prepare.json"), `${JSON.stringify({ ports, failed }, null, 2)}\n`);
  console.log(failed ? `cli-test: prepare stopped at "${failed.step}"; the check reports it` : `cli-test: prepared in ${dir}`);
}

/**
 * The Playwright config of the run: the backend and the built frontend as web servers, and a JSON
 * report at `report`. Its time limits are 4 and 3 times Playwright's (30 s a test, 5 s an expect):
 * the Check runner shares its machine with other checks. In a run there on 2026-12-23 the suite took
 * 4.5 min against 47 s hosted, and the longest spec passed its 30 s on each try. On the Factory box,
 * at a load average of 80, that spec then took 1.2 min.
 */
const playwrightConfig = (report) => `import { defineConfig, devices } from '@playwright/test';

export default defineConfig({
  testDir: './e2e',
  timeout: 120000,
  expect: { timeout: 15000 },
  fullyParallel: false,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 2 : 0,
  workers: 1,
  reporter: [['list'], ['json', { outputFile: ${JSON.stringify(report)} }], ['html', { open: 'never' }]],
  use: {
    baseURL: 'http://localhost:4200',
    trace: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: [
    {
      command: 'dotnet run --no-build -c Release --urls=http://localhost:5000',
      cwd: '../Backend/${APP_NAME}.WebAPI',
      port: 5000,
      timeout: 120000,
      reuseExistingServer: false,
      stdout: 'pipe',
      stderr: 'pipe',
    },
    {
      command: 'npx -y ${SERVE} dist/${APP_NAME}/browser -l 4200 -s',
      url: 'http://localhost:4200',
      timeout: 120000,
      reuseExistingServer: false,
      stdout: 'pipe',
      stderr: 'pipe',
    },
  ],
});
`;

/** The steps of `run` for the state folder `dir` and its prepared `ports`, before Playwright. */
function runSteps(dir, ports) {
  const app = join(dir, "apps", APP_FOLDER);
  const backend = join(app, "Backend");
  const startup = `--startup-project ../${APP_NAME}.WebAPI/${APP_NAME}.WebAPI.csproj`;
  return [
    {
      name: "start Postgres",
      script: [
        `docker start ${POSTGRES} >/dev/null`,
        `(${waitFor(postgresReady, "Postgres")})`,
        `docker exec ${POSTGRES} psql -U postgres -qc 'DROP DATABASE IF EXISTS ${DATABASE} WITH (FORCE)'`,
      ].join("\n"),
    },
    // The same folder each run, so NuGet's restore of the copy finds its own assets and needs no network.
    { name: "copy the new app", script: `rm -rf '${app}'\ncp -a '${join(dir, "pristine", APP_FOLDER)}' '${app}'` },
    {
      name: "add the test entities with the CLI",
      cwd: app,
      script: ["Product", "Project", "TaskComment", "ProjectCharter"].map((entity) => `'${join(dir, "tools/spiderly")}' add-new-entity --name ${entity}`).join("\n"),
    },
    { name: "copy the test fixtures", script: `bash tests/e2e-fixtures/setup.sh ${APP_NAME} '${app}'` },
    { name: "build the backend", cwd: backend, script: "dotnet restore\ndotnet build -c Release --no-restore" },
    {
      name: "migrate the database",
      cwd: join(backend, `${APP_NAME}.Infrastructure`),
      script: `dotnet ef migrations add AddTestEntities ${startup}\ndotnet ef database update ${startup}`,
    },
    { name: "build the frontend", cwd: join(app, "Frontend"), script: "npm run build -- --configuration=development" },
  ];
}

/** `run`: the check. Exits 0 when green, else 1 after one Failing item line for each item. */
async function run() {
  let dir = stateDirOf(treeKey());
  if (!treeKey() || !existsSync(join(dir, "prepare.json"))) {
    await prepare({ always: true });
    dir = stateDirOf(treeKey());
  }
  const { ports, failed } = JSON.parse(readFileSync(join(dir, "prepare.json"), "utf8"));
  const red = (items) => {
    for (const item of items) console.log(itemLine(item));
    return 1;
  };
  if (failed) {
    console.log(`cli-test: "${failed.step}" failed when this tree was prepared:\n${failed.tail}`);
    return red([stepItem(failed.step, failed.tail)]);
  }
  try {
    for (const { name, script, cwd } of runSteps(dir, ports)) {
      console.log(`cli-test: ${name}`);
      const ran = await bash(script, { cwd });
      if (!ran.ok) return red([stepItem(name, tailOf(ran.output))]);
    }
    const frontend = join(dir, "apps", APP_FOLDER, "Frontend");
    const report = join(dir, "playwright-report.json");
    rmSync(report, { force: true });
    writeFileSync(join(frontend, "playwright.config.ts"), playwrightConfig(report));
    console.log("cli-test: Playwright E2E tests");
    const ran = await bash("npx playwright test", { cwd: frontend });
    if (ran.ok) return 0;
    const items = existsSync(report) ? playwrightItems(JSON.parse(readFileSync(report, "utf8"))) : [];
    return red(items.length ? items : [stepItem("Playwright E2E tests", tailOf(ran.output))]);
  } finally {
    await bash(`docker stop ${POSTGRES} >/dev/null 2>&1 || true`);
  }
}

const [command, ...rest] = process.argv.slice(2);
if (rest.length || !["prepare", "run"].includes(command)) {
  console.error(USAGE);
  process.exitCode = 2;
} else if (command === "prepare") await prepare();
else process.exitCode = await run();
