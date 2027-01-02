# Contributing

Everything runs in Docker, everything is tested, and every change goes through a
pull request gated on CI. A merge to `master` deploys straight to the live site,
so nothing lands until the checks are green.

## Getting started

The host needs only Docker and git. The toolchain lives in containers.
Run `make` on its own to list every target.

```bash
make ports      # which compose project and host ports this copy uses
make up         # the whole site and its database
make dev        # hot reloading dev server
make test       # client unit tests, against the working tree
make servertest # server tests, against the working tree and the compose Postgres
make dbtest     # only the tests that need Postgres
make lint       # biome lint and format check
make budget     # page weight, in bytes, against scripts/page-budgets.json
make e2e        # Playwright against the production image and its database
make check      # the gate CI runs: the hermetic stages, then the database and browser suites
```

Ports and container names are derived from the directory, so several worktrees
of this repository run side by side without colliding and `make clean` only
takes down the copy you are standing in. `make ports` says where yours is.

`make check` builds the same Dockerfile stages CI builds (`clienttest`,
`clientlint`, `servertest`, `clientbudget`), so if it is green on your
machine, CI will agree. Both run the same containers. Tests marked
`[PostgresFact]` need a real database, which a `docker build` cannot reach, so
the hermetic stage excludes them by their trait and counts them, and
`scripts/server-db-tests.sh` runs them against the compose Postgres instead,
in `make check` and in CI on the job that boots the compose database. The
hermetic stage tolerates no skip at all: `scripts/check-server-tests.sh` reads
the run's summary and fails on one, so a stray `Skip =` cannot hide behind the
Postgres tests, and it proves it can fail (`--self-test`) before every run.

`make e2e` is the browser's view: Playwright, in the image that matches
`e2e/package.json`, against the production image and its database as `make
up` runs them. It runs on desktop Chromium, Firefox and WebKit, and on a
Chromium phone and a WebKit phone. It books a time, joins and works the
queue, and drives the planner, the study plans and the fitness console the
way their users do. Compose configures no SMS provider, so every text goes to
the logging sender. It checks what no unit test can: the bundle arrives
compressed, hashed assets are immutable and the document is not, nothing
static sets a cookie, and every prerendered page reads with JavaScript off.
It then restarts the app, keeps the database, and runs the owner suite on
Chromium again, so state left by an earlier run cannot pass unseen.
`make e2e E2E_ENGINE=webkit` runs one engine, and CI runs the three as three
jobs.
Traces land in `e2e-test-results/` when it fails.

`e2e/a11y.spec.ts` runs axe over every route in `/app-routes.json`, in both
color schemes, and fails on a serious or critical violation. A violation that
needs a design decision goes in `e2e/a11y-allowlist.json` with the route, the
rule and the reason. An entry that no longer fires fails as well.

`e2e/touch-inputs.owner.spec.ts` opens the same routes 375 px wide as the
owner and fails on an input, select, or text area whose text computes under
16 px, the size below which iOS zooms the page on focus.
`e2e/toggle-contrast.owner.spec.ts` measures every toggle button, tab, and
chip on `/alerts`, `/dates`, `/fitness`, and `/training` in both color
schemes and fails under 4.5:1.

`make check` also runs `scripts/check-held-majors.sh`, which fails when a
dependency's next major cannot be taken: an npm major that cannot install
beside the rest of its manifest, or a NuGet major that ships no framework the
referencing project can consume. Dependabot only offers a bump the project can
take, so without it such a pin ages with nothing red. The fix is a manifest of
its own for an npm package or a target framework move for a NuGet one. A case
you accept goes in `.held-majors` with its reason, and the check tells you
when that entry can be dropped.

`make budget` fails when the production client build outgrows
`scripts/page-budgets.json`: the entry script and stylesheet, what the home
page fetches first, and each prerendered page. Each is measured as Brotli, the
way the site sends it: a script as the `.br` copy the build writes at quality
11, a page at quality 5. Each number sits at most 10% above what the build
measures, so ordinary work does not trip them and a heavy dependency or an
inlined blob does. The entry script goes to every visitor, so the check also
counts the API addresses it names and fails on more than the file allows. An
address a page's head needs comes from `site/firstRequests.ts`, never from a
feature's API client. It also fails when a budget
sits more than 10% above the build: a change that makes a page smaller lowers
its budget in the same pull request, to the number the failure prints. When
growth is deliberate, raise the number in the same pull request and say why in
its description. A new prerendered page needs a budget of its own, and the
failure message prints the size to start from.

The server tests are build-and-run gates: a shared machine makes wall-clock
numbers noise. The tests that time a fit print what they measured and assert a
budget only when `ABERA_ENFORCE_TIMING` is set, so profile on a quiet machine
with `ABERA_ENFORCE_TIMING=1 make servertest`.

## Making a change

- Write tests first, from the entry point a user hits (an HTTP request, a page
  interaction). A change in behavior needs a test that fails without it.
- Keep pull requests small and single-purpose, and fill in the pull request
  template (`.github/PULL_REQUEST_TEMPLATE.md`).
- Dependency lock files are enforced: `npm ci` and locked-mode NuGet
  restore fail the build when a manifest and its lock file disagree, so
  commit the regenerated lock file with any dependency change.
- Nothing merges on a red check. The `master` ruleset requires signed
  commits and every PR-gating job: the container test/lint/build jobs and the
  workflow lint from `Checks`, the three CodeQL `analyze` legs, the trivy
  container scan, the ZAP baseline scan and dependency review. A failing
  check is the review: fix it rather than working around it. The
  required list is mirrored in `.github/required-checks`, and
  `scripts/check-required-contexts.sh` fails CI if it drifts from the
  workflows.

## Versions

The site publishes nothing anyone builds on, so it has no SemVer number.
Every manifest says 0.0.0, and `scripts/check-version.sh` holds them there.
A deploy worth rolling back to gets a date tag, `vYYYY.MM.DD`, from the
milestone workflow:

```bash
gh workflow run milestone.yml -f notes="What this milestone is"
```

It tags the commit production runs and names the previous tag as the
rollback point. The v1 and v2 tags from before 2026-09-27 stay as they are.

## Licensing

By contributing you agree that your contributions are licensed under the
repository's [license](LICENSE) (inbound = outbound). There is no CLA.

## Security issues

Do not open a public issue for a vulnerability. Use the private reporting
flow described in [SECURITY.md](SECURITY.md).
