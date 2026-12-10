import { strict as assert } from 'node:assert';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { after, test } from 'node:test';

import { BUILD, SKIP, ignoredBuildStep } from './vercel-ignored-build.mjs';

// A repo shaped like spiderly: its first commit is the previous deployment, and each test commits
// one change on top of it.
const repo = mkdtempSync(join(tmpdir(), 'vercel-ignored-build-'));
after(() => rmSync(repo, { recursive: true, force: true }));

const git = (...args) => execFileSync('git', args, { cwd: repo, encoding: 'utf8' }).trim();
function write(path, text) {
  mkdirSync(dirname(join(repo, path)), { recursive: true });
  writeFileSync(join(repo, path), text);
}
function commit(path) {
  write(path, `${path} at ${git('rev-list', '--all', '--count')}\n`);
  git('add', '-A');
  git('-c', 'user.name=test', '-c', 'user.email=test@example.com', 'commit', '-q', '-m', path);
  return git('rev-parse', 'HEAD');
}

git('init', '-q');
const previous = commit('website/content/docs/index.mdx');
commit('framework-metadata.json');
commit('Spiderly.Shared/Helper.cs');

/** What the step answers for the change from `previous` to a new commit of `path`. */
function stepFor(path) {
  git('checkout', '-q', '--detach', previous);
  const head = commit(path);
  return ignoredBuildStep(previous, head, join(repo, 'website'));
}

test('a change under website/ builds the site', () => {
  assert.equal(stepFor('website/content/docs/getting-started.mdx'), BUILD);
});

test('a change to the framework metadata builds the site', () => {
  assert.equal(stepFor('framework-metadata.json'), BUILD);
});

test('a .NET-only change skips the build', () => {
  assert.equal(stepFor('Spiderly.Shared/Helpers/Helper.cs'), SKIP);
});

test('no previous deployment builds the site', () => {
  assert.equal(ignoredBuildStep(undefined, 'HEAD', repo), BUILD);
});

test('a previous deployment the clone lacks builds the site', () => {
  assert.equal(ignoredBuildStep('1'.repeat(40), 'HEAD', repo), BUILD);
});
