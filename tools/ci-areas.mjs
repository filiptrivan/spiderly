#!/usr/bin/env node
// The areas of this repo whose checks a change makes due: the framework (.NET and Angular) and the
// docs site in website/. A change to website/ alone runs no framework job, and a framework change
// that leaves framework-metadata.json alone runs no site job. The site reads that file
// (website/src/lib/reference-table-data.ts), so a change to it is due in both areas.
//
// Its readers: CI's `changes` job (.github/workflows/ci.yml), which gives each job its area; the
// site's Ignored Build Step on Vercel (website/scripts/vercel-ignored-build.mjs); and, as regular
// expressions of their own, the `reaches` of .pre-push-checks.json, which ci-areas.test.mjs pins to
// these areas.
//
//   node tools/ci-areas.mjs <base> <head>
//
// Writes `<area>=true|false`, one line for each area, to $GITHUB_OUTPUT, or to stdout without it.
// Every area is due when git cannot name the change's paths: a first push of a branch (its base is
// all zeros), a base the clone lacks, or no base at all (a manual run).

import { spawnSync } from "node:child_process";
import { appendFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const METADATA = "framework-metadata.json";
const inSite = (path) => path.startsWith("website/");

/** Each area, by its name, as whether a path of a change makes its checks due. */
export const AREAS = {
  framework: (path) => !inSite(path),
  website: (path) => inSite(path) || path === METADATA,
};

/** Each area's name, mapped to whether one of `paths` (each from the repo's top) makes it due. */
export const areasOf = (paths) => Object.fromEntries(Object.entries(AREAS).map(([name, reaches]) => [name, paths.some(reaches)]));

/**
 * The paths that change from `base` to `head` in the repo at `cwd`, each from the repo's top, or
 * null when git cannot name them. Two dots: a push's `before` is the tip the push moved from.
 */
export function changedPaths(base, head, cwd = undefined) {
  if (!base || /^0+$/.test(base)) return null;
  const diff = spawnSync("git", ["diff", "--name-only", "--no-renames", `${base}..${head}`], { cwd, encoding: "utf8" });
  if (diff.status !== 0) return null;
  return diff.stdout.split("\n").filter(Boolean);
}

/** Each area's name, mapped to whether the change from `base` to `head` makes it due, or every area when git cannot name the change's paths. */
export function dueAreas(base, head, cwd = undefined) {
  const paths = changedPaths(base, head, cwd);
  return paths ? areasOf(paths) : Object.fromEntries(Object.keys(AREAS).map((name) => [name, true]));
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const [base, head = "HEAD"] = process.argv.slice(2);
  const lines = Object.entries(dueAreas(base, head)).map(([name, due]) => `${name}=${due}\n`).join("");
  if (process.env.GITHUB_OUTPUT) appendFileSync(process.env.GITHUB_OUTPUT, lines);
  process.stdout.write(lines);
}
