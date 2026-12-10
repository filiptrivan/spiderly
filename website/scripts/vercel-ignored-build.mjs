// The site's Ignored Build Step on Vercel (vercel.json `ignoreCommand`): Vercel builds the site
// only when the change is due in the site's area (tools/ci-areas.mjs `AREAS.website`).
//
// Vercel reads the exit code: 1 builds, 0 skips. Vercel runs it in website/, the project's Root
// Directory, with the commit it would build checked out. VERCEL_GIT_PREVIOUS_SHA is the commit of
// the branch's last good deployment. Without it, as on a branch's first deployment, or when the
// shallow clone lacks that commit, the site builds, since a skipped build leaves the site old.

import { fileURLToPath } from 'node:url';
import { dueAreas } from '../../tools/ci-areas.mjs';

export const BUILD = 1;
export const SKIP = 0;

/** The exit code for a change from `previous` to `head` in the repo at `cwd`. */
export const ignoredBuildStep = (previous, head = 'HEAD', cwd = undefined) =>
  dueAreas(previous, head, cwd).website ? BUILD : SKIP;

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const code = ignoredBuildStep(process.env.VERCEL_GIT_PREVIOUS_SHA);
  console.log(code === BUILD ? 'The change reaches the site: Vercel builds it.' : 'The change leaves the site alone: Vercel skips the build.');
  process.exit(code);
}
