import { strict as assert } from 'node:assert';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { after, test } from 'node:test';

import { BUILD, SKIP, ignoredBuildStep } from './vercel-ignored-build.mjs';

// The exit code Vercel reads. Which paths reach the site is tools/ci-areas.test.mjs's to test.
const repo = mkdtempSync(join(tmpdir(), 'vercel-ignored-build-'));
after(() => rmSync(repo, { recursive: true, force: true }));

const git = (...args) => execFileSync('git', args, { cwd: repo, encoding: 'utf8' }).trim();
function commit(path) {
  mkdirSync(dirname(join(repo, path)), { recursive: true });
  writeFileSync(join(repo, path), `${path}\n`);
  git('add', '-A');
  git('-c', 'user.name=test', '-c', 'user.email=test@example.com', 'commit', '-q', '-m', path);
  return git('rev-parse', 'HEAD');
}

git('init', '-q');
const deployed = commit('website/content/docs/index.mdx');
const dotnet = commit('Spiderly.Shared/Helpers/Helper.cs');
const site = commit('website/content/docs/getting-started.mdx');
const metadata = commit('framework-metadata.json');

test('a change that reaches the site builds it', () => {
  assert.equal(ignoredBuildStep(dotnet, site, join(repo, 'website')), BUILD);
});

test('a change to the framework metadata builds the site', () => {
  assert.equal(ignoredBuildStep(site, metadata, join(repo, 'website')), BUILD);
});

test('a change that leaves the site alone skips the build', () => {
  assert.equal(ignoredBuildStep(deployed, dotnet, join(repo, 'website')), SKIP);
});

test('no previous deployment builds the site', () => {
  assert.equal(ignoredBuildStep(undefined, site, repo), BUILD);
});
