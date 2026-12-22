// The Package release of each merge to main (umbrella ADR 0309). semantic-release runs it from this
// folder (`npm run release`), so each path here is from tools/release.
//
// - The version: the commit types since the last v* tag, as CODING_STANDARDS.md → "Versions" says.
//   The conventionalcommits preset reads a `feat!:` as breaking; the default angular preset does not.
// - The tag holds the version, and nothing writes to main: there is no @semantic-release/git.
// - Publish order: NuGet first, then npm, then the GitHub release. A NuGet failure stops the run before
//   npm, so the two registries stay at the same version.
// - A red run opens one issue in spiderly with `ready-for-agent` (ADR 0309 decision 4). The next green
//   run closes it.

export default {
  branches: ["main"],
  tagFormat: "v${version}",
  plugins: [
    // A revert releases nothing of its own: the analyzer's default rules would give it a patch.
    ["@semantic-release/commit-analyzer", { preset: "conventionalcommits", releaseRules: [{ revert: true, release: false }] }],
    ["@semantic-release/release-notes-generator", { preset: "conventionalcommits" }],
    // MinVer reads the tag semantic-release made just before the publish step.
    ["@semantic-release/exec", { publishCmd: "./publish-nuget.sh ${nextRelease.version}" }],
    // npm Trusted Publishing: the job's OIDC token, with provenance. Without a Trusted Publisher, NPM_TOKEN.
    ["@semantic-release/npm", { pkgRoot: "../../Angular/dist/spiderly" }],
    [
      "@semantic-release/github",
      {
        assets: [{ path: "nupkg/*.nupkg" }],
        failLabels: ["ready-for-agent"],
        // No comment and no label on each released pull request and issue: the GitHub release lists them.
        successComment: false,
        releasedLabels: false,
      },
    ],
  ],
};
