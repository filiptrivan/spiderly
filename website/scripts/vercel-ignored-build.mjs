// The site's Ignored Build Step on Vercel (vercel.json `ignoreCommand`): Vercel builds the site
// only when a change reaches it, website/ or the framework metadata it reads (tools/ci-areas.mjs,
// the site's area, which CI uses too). A framework-only merge spends no Vercel build.
//
// Vercel reads the exit code: 1 builds, 0 skips. Vercel runs it in website/, the project's Root
// Directory, with the commit it would build checked out. VERCEL_GIT_PREVIOUS_SHA is the commit of
// the branch's last good deployment. Without it, as on a branch's first deployment, or when the
// shallow clone lacks that commit, the site builds: a needless build costs minutes, and a skipped
// one leaves the site old.

import { fileURLToPath } from 'node:url';
import { AREAS, changedPaths } from '../../tools/ci-areas.mjs';

export const BUILD = 1;
export const SKIP = 0;

/** The exit code for a change from `previous` to `head` in the repo at `cwd`. */
export function ignoredBuildStep(previous, head = 'HEAD', cwd = undefined) {
  const paths = changedPaths(previous, head, cwd);
  if (!paths) return BUILD;
  return paths.some(AREAS.website) ? BUILD : SKIP;
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const code = ignoredBuildStep(process.env.VERCEL_GIT_PREVIOUS_SHA);
  console.log(code === BUILD ? 'The change reaches the site: Vercel builds it.' : 'The change leaves the site alone: Vercel skips the build.');
  process.exit(code);
}
