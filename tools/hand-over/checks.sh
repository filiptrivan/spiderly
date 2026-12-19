#!/usr/bin/env bash
# Spiderly's hand-over checks: what the Merge command runs before it hands a change to the Merge
# queue, on the change merged with the Base branch's tip. The rows of .pre-push-checks.json marked "handOver" call it, one check each:
#
#   bash tools/hand-over/checks.sh dotnet-build | dotnet-tests | angular-types | angular-specs
#
# The Merge command gives the Base branch's tip at $HAND_OVER_BASE and the ci-workflows clone at
# $CI_WORKFLOWS. A red prints its Failing items
# (ci-workflows failing-items/run.mjs). The queue still runs the whole .NET and Angular suites.
set -euo pipefail

items() { node "$CI_WORKFLOWS/failing-items/run.mjs" "$@"; }

# The Angular packages of Angular/package-lock.json. npm ci runs again only when the lock differs from
# the copy that the last install left in node_modules, since a worktree's first install takes minutes.
angular_packages() {
    if ! cmp -s Angular/package-lock.json Angular/node_modules/.hand-over-lock; then
        (cd Angular && npm ci --prefer-offline --no-audit --no-fund && cp package-lock.json node_modules/.hand-over-lock)
    fi
}

case "${1:-}" in
    # The Release build of the solution: the libraries, the source generators and the test projects.
    dotnet-build)
        items -- dotnet build Spiderly.sln -c Release ${CORE_SLOTS_WORKERS:+"-m:$CORE_SLOTS_WORKERS"}
        ;;
    # Of each test project, the classes that name a type of a C# file the change adds or changes
    # (ci-workflows changed-tests/changed-tests.mjs). A change that no class names runs none.
    dotnet-tests)
        mapfile -t projects < <(git ls-files '*.Tests.csproj')
        chosen="$(node "$CI_WORKFLOWS/changed-tests/changed-tests.mjs" dotnet --base "$HAND_OVER_BASE" "${projects[@]}")"
        if [ -z "$chosen" ]; then
            echo "hand-over: no test class names a type of the change's C# files, so no .NET test runs"
            exit 0
        fi
        trx="$(mktemp -d)"
        trap 'rm -rf "$trx"' EXIT
        while IFS=$'\t' read -r project filter; do
            echo "hand-over: running the tests of the change in $project"
            items --trx "$trx" -- dotnet test "$project" -c Release --logger trx --results-directory "$trx" --filter "$filter"
        done <<<"$chosen"
        ;;
    # The TypeScript check of the Angular library, with no output.
    angular-types)
        angular_packages
        cd Angular
        items -- npx --no-install tsc --noEmit --pretty false -p projects/spiderly/tsconfig.lib.json
        ;;
    # Karma on each spec of the library that the change changes, or that imports a file it changes by
    # name (`from '…/<name>'`). An import through another file does not count. None named runs none.
    angular-specs)
        specs=()
        while IFS= read -r path; do
            case "$path" in
                *.spec.ts) specs+=("$path") ;;
                *)
                    name="$(basename "$path" .ts)"
                    while IFS= read -r spec; do specs+=("$spec"); done < <(git grep -l -E "from ['\"][^'\"]*/${name//./\\.}['\"]" -- 'Angular/projects/spiderly/src/*.spec.ts' || true)
                    ;;
            esac
        done < <(git diff --name-only --diff-filter=d "$HAND_OVER_BASE" HEAD -- 'Angular/projects/spiderly/src/*.ts')
        if [ "${#specs[@]}" -eq 0 ]; then
            echo "hand-over: no Angular spec is the change's or imports a file of it, so Karma runs none"
            exit 0
        fi
        angular_packages
        mapfile -t includes < <(printf '%s\n' "${specs[@]}" | sort -u | sed 's|^Angular/|--include=|')
        cd Angular
        items --karma projects/spiderly -- npx --no-install ng test spiderly --watch=false --browsers=ChromeHeadlessNoSandbox "${includes[@]}"
        ;;
    *)
        echo "usage: bash tools/hand-over/checks.sh dotnet-build | dotnet-tests | angular-types | angular-specs" >&2
        exit 2
        ;;
esac
