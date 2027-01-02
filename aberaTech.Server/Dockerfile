# One node image for the client build, its tests, its lint pass and the dev
# server. A named stage rather than an ARG deliberately: Dependabot cannot see
# an image behind ARG indirection, but it watches a literal FROM, and every
# consumer derives from this one stage so a bump moves them all together.
FROM node:26@sha256:438603bbb5cda404b9416f0b5c8026f61501ab911760d861ec28c36b5d675725 AS nodebase

# Prose linter, for scripts/check-prose.sh. Never built into anything: the
# stage exists so the image is a FROM line Dependabot sees and bumps, and the
# script reads it from here rather than pinning a version of its own.
FROM jdkato/vale:v3.33.1@sha256:730cdabcecbf5f24705abd86daca6044a0a9ad6cdcb70b65351ffd44d9b23c12 AS vale

# The scanners CI runs, for their versions only: trivy-action and
# sbom-action take a version input, and these FROM lines are what
# Dependabot bumps. Nothing is built from them.
FROM aquasec/trivy:0.77.0@sha256:6c905f47039ccead7e05e9c452b9a880e02d5a410d7eb6b70fa71fd9f7f54a36 AS trivy
FROM anchore/syft:v1.58.0@sha256:1be4f32a53fdf0e20751603b88a26853044648089a017cc5cad7f5778a9fda03 AS syft

# Workflow and script linter, for `make lint-ci` and the CI lint job. Never
# built into anything, like the vale stage. The image carries actionlint and
# the shellcheck it runs on embedded run: blocks, and this FROM line is what
# Dependabot bumps.
FROM rhysd/actionlint:1.7.12@sha256:b1934ee5f1c509618f2508e6eb47ee0d3520686341fec936f3b79331f9315667 AS actionlint

# Base stage for .NET runtime
# Chiseled: distroless-style, no shell, no package manager, non-root by
# default - and none of the ~30 unfixable distro CVEs the full image carries.
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled@sha256:a6fc620aae47a926d932f1e076c5f0e97028e39ae3619ddffb8bdc7570b163d4 AS base
ARG IN_DOCKER
ENV IN_DOCKER=$IN_DOCKER

WORKDIR /app
EXPOSE 8080
EXPOSE 8081

# Debugging: Print the value of the IN_DOCKER argument

# Base stage for client (React app)
#
# npm ci rather than npm install, here and in every stage below: the lockfile is
# committed, so the build should install exactly what it describes and fail
# loudly when it and package.json disagree, rather than quietly resolving
# something new on each build.
FROM nodebase AS clientbase
WORKDIR /client

# Install dependencies for the React app
COPY ["aberatech.client/package.json", "aberatech.client/package-lock.json", "./"]
RUN npm ci

# Client build stage
FROM clientbase AS clientbuild
COPY ["aberatech.client/", "./"]

# Build the React app
RUN IN_DOCKER=true npm run build

# Debugging: Validate that the dist folder is built
# List out the contents of the /client/dist folder to ensure it's built correctly
RUN echo "Contents of /client/dist (to verify React assets exist):" && \
    ls -l /client/dist && \
    echo "Contents of /client/dist/assets:" && \
    ls -l /client/dist/assets

# Page weight budgets. A leaf, like clienttest below: the production image
# never pays for it, but it measures the very build the production image
# ships, because it sits on top of the clientbuild stage rather than building
# again.
#
# The self-test runs first, every time: it shows the checker failing on
# fixtures that are over budget before the checker is trusted to say this
# build is not. Node comes from nodebase, so there is no version to pin here.
#
#   docker build --target clientbudget -f aberaTech.Server/Dockerfile .
#   make budget
FROM clientbuild AS clientbudget
COPY ["scripts/check-page-budgets.mjs", "scripts/check-page-budgets.selftest.mjs", "scripts/page-budgets.json", "/budget/"]
RUN node /budget/check-page-budgets.selftest.mjs && \
    node /budget/check-page-budgets.mjs /client/dist /budget/page-budgets.json

# Every route rendered to HTML, for the prose gate to read. A leaf: nothing
# ships from here. The app pages (/fitness, /schedule, /links, /devbox) are
# not prerendered into the image on purpose, so their copy was never linted;
# tools/render-copy.mjs renders them with the same renderer for the
# clientprose stage below.
FROM clientbuild AS clientcopy
RUN node tools/render-copy.mjs

# The writing rules, on the pages a reader gets. A leaf, like clientbudget:
# it lints the prerendered HTML the production image ships, so the guides
# are checked as read rather than as source. scripts/check-prose.sh covers
# the Markdown; this covers the site. Same rules, same image.
#
# Based on the vale stage rather than on clientbuild: the vale binary is
# linked against musl and does not run in the Debian node image, so the
# built pages are copied in here instead.
#
#   docker build --target clientprose -f aberaTech.Server/Dockerfile .
#   make prose
FROM vale AS clientprose
COPY --from=clientbuild /client/dist /client/dist
COPY --from=clientcopy /client/dist-copy /client/dist-copy
COPY [".vale.ini", "/prose/.vale.ini"]
COPY [".vale/", "/prose/.vale/"]
# The fixtures first, every time: the failing one must fail and the clean one
# must pass, so a rule or a config path that has stopped working is caught
# here rather than trusted. Then the pages: the ones the image ships, and the
# app pages rendered by clientcopy, which the image cannot ship prerendered.
RUN ! vale --config=/prose/.vale.ini --output=line /prose/.vale/fixtures/fails.md > /dev/null \
    && vale --config=/prose/.vale.ini --output=line /prose/.vale/fixtures/passes.md \
    && find /client/dist /client/dist-copy -name '*.html' ! -name spa.html -print0 \
    | xargs -0 vale --config=/prose/.vale.ini --output=line

# Client development server.
#
# Holds the dependency tree and nothing else: compose.yaml bind mounts the
# source over /client at run time, so edits on the host reload here. The
# anonymous volume declared there keeps this image's node_modules from being
# hidden by that mount.
#
# IN_DOCKER=true makes vite.config.ts skip generating an HTTPS certificate with
# dotnet dev-certs, which has no dotnet to run and no purpose in a container.
# --host 0.0.0.0 is required: vite binds to localhost by default, which inside a
# container is not reachable from the host.
FROM clientbase AS clientdev
ENV IN_DOCKER=true
EXPOSE 3000
CMD ["npx", "vite", "--host", "0.0.0.0", "--port", "3000"]

# Client test stage. A leaf: nothing downstream copies from it, so the
# production image build never pays for it.
#
#   docker build --target clienttest -f aberaTech.Server/Dockerfile .
#   make test
FROM clientbase AS clienttest
COPY ["aberatech.client/", "./"]
# --coverage activates the thresholds in vitest.config.ts, which fail the run
# below their floors on their own.
RUN npx tsc -b && npm run test -- --coverage

# Lint and format tooling. Biome lives in the root package rather than the
# client one, and biome.json sits beside it, so this stage reproduces the
# repository root rather than just the client directory. The build context is the repository root, so all of it is
# reachable.
#
# Split from the stage below on purpose: `make fmt` has to be able to start a
# container and rewrite files even when the tree does not currently pass, which
# it could not do if installing the tooling and checking the code were one step.
FROM nodebase AS clienttools
WORKDIR /repo
COPY ["package.json", "package-lock.json", "./"]
RUN npm ci

# The style gate. A leaf, like clienttest.
#
#   docker build --target clientlint -f aberaTech.Server/Dockerfile .
#   make lint
FROM clienttools AS clientlint
COPY . .
RUN npx biome check .

# .NET build stage.
#
# Project files are copied before source so that editing a .cs file does not
# invalidate the restore layer. Both projects are copied at their real paths
# rather than flattened into /src: the server references aberaTech.Scheduling by
# relative path, and a flattened layout silently resolves that reference to
# nothing.
FROM mcr.microsoft.com/dotnet/sdk:11.0-resolute@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
ARG BUILD_CONFIGURATION=Release
ARG IN_DOCKER
ENV IN_DOCKER=$IN_DOCKER

WORKDIR /src

# Directory.Build.props turns on RestorePackagesWithLockFile and
# Directory.Packages.props holds every package version (central package
# management); the committed packages.lock.json files plus
# RestoreLockedMode=true make every restore reproduce exactly what was
# reviewed, and fail loudly when the versions and a lock file disagree — the
# NuGet equivalent of `npm ci`. Both props files must be here before restore
# or the csproj files would name packages with no versions.
COPY ["Directory.Build.props", "Directory.Packages.props", "./"]
COPY ["aberaTech.Server/aberaTech.Server.csproj", "aberaTech.Server/packages.lock.json", "aberaTech.Server/"]
COPY ["aberaTech.Scheduling/aberaTech.Scheduling.csproj", "aberaTech.Scheduling/packages.lock.json", "aberaTech.Scheduling/"]
COPY ["aberaTech.Postgres/aberaTech.Postgres.csproj", "aberaTech.Postgres/packages.lock.json", "aberaTech.Postgres/"]
COPY ["aberaTech.Fitness/aberaTech.Fitness.csproj", "aberaTech.Fitness/packages.lock.json", "aberaTech.Fitness/"]
RUN dotnet restore "aberaTech.Server/aberaTech.Server.csproj" -p:SkipClientProject=true -p:RestoreLockedMode=true

COPY aberaTech.Server ./aberaTech.Server
COPY aberaTech.Scheduling ./aberaTech.Scheduling
COPY aberaTech.Postgres ./aberaTech.Postgres
COPY aberaTech.Fitness ./aberaTech.Fitness
RUN dotnet build "aberaTech.Server/aberaTech.Server.csproj" \
    -c $BUILD_CONFIGURATION -o /app/build -p:SkipClientProject=true --no-restore

# The scheduling unit tests. A leaf, like clienttest: the production image never
# pays for it.
#
# They cover the daylight saving arithmetic, the queue projection and the
# delivery retry schedule — the three things that are wrong in every scheduling
# tool that has ever sent somebody to the wrong meeting at the wrong time.
#
#   docker build --target servertest -f aberaTech.Server/Dockerfile .
#   make servertest
FROM build AS servertest
ARG BUILD_CONFIGURATION=Release
COPY ["aberaTech.Server.Tests/aberaTech.Server.Tests.csproj", "aberaTech.Server.Tests/packages.lock.json", "aberaTech.Server.Tests/"]
RUN dotnet restore "aberaTech.Server.Tests/aberaTech.Server.Tests.csproj" -p:SkipClientProject=true -p:RestoreLockedMode=true
COPY aberaTech.Server.Tests ./aberaTech.Server.Tests
# Tests plus a line-coverage floor, enforced here so `make check` and CI gate
# identically. coverlet.collector writes a cobertura report (generated route
# handlers and EF migrations excluded — they inflate the denominator without
# being testable logic); the floor sits below the measured value so a reasonable refactor
# doesn't break the build, while deleting tests or landing a large untested
# feature does. A ratchet to raise as coverage grows, not a target: measured
# 30.5% on 2026-08 and 51.4% on 2026-09-08 against a floor of 25; measured
# 81.2% on 2026-09-19 (871 hermetic tests), when the floor moved to 60;
# measured 81.6% lines and 67.3% branches on 2026-09-22 (899 tests), when
# the floor moved to 75.
#
# Honest about what it did not run. There is no database inside `docker
# build`, so the [PostgresFact] tests are excluded by their trait — the same
# Category=Postgres filter scripts/server-db-tests.sh selects them with — and
# counted, rather than run and left to skip themselves: a skip the gate
# expected was cover for any skip it did not, and a stray Skip= anywhere
# would have passed unseen behind ten expected ones. check-server-tests.sh
# reads the runner's summary and the report, prints one line with the
# coverage, the counts and how many tests were deferred to the compose
# database, and fails on any skip, any failure, nothing deferred, or coverage
# under the floor. Its self-test runs first, every time, so a checker that
# has stopped failing is caught before it is trusted.
#
# SingleHit=true: coverlet's default counts every hit of every location, and
# that counter sits inside the model-fitting loops the Fitness tests drive
# hard. Measured 2026-09-08 in this image: the 652 tests take 15 s bare and
# 8 m 38 s under default instrumentation (one posterior test alone went from
# 6 s to 267 s); with SingleHit they take 28 s and report the same 51.4%
# line-rate, because covered-or-not is all the floor below reads. Hit counts
# are the only thing given up, and nothing here consumes them. This stage
# was the long pole of every pull request, at 5 to 15 minutes on the shared
# runners, for that one default.
#
# bash with pipefail for the RUN below: the run's output is tee'd to a file
# the checker reads, and under sh a failing `dotnet test` behind a pipe
# would exit 0.
COPY ["scripts/check-server-tests.sh", "/gate/"]
ARG SERVER_COVERAGE_MIN=75
SHELL ["/bin/bash", "-o", "pipefail", "-c"]
RUN /gate/check-server-tests.sh --self-test && \
    dotnet test "aberaTech.Server.Tests/aberaTech.Server.Tests.csproj" -c $BUILD_CONFIGURATION --no-restore -p:SkipClientProject=true -p:RestoreLockedMode=true \
      --filter "Category!=Postgres" \
      --collect:"XPlat Code Coverage" -- DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.ExcludeByFile="**/Migrations/*.cs,**/GeneratedRouteBuilderExtensions.g.cs" DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.SingleHit=true \
      2>&1 | tee /tmp/servertest.log && \
    deferred="$(dotnet test "aberaTech.Server.Tests/aberaTech.Server.Tests.csproj" -c $BUILD_CONFIGURATION --no-build -p:SkipClientProject=true --list-tests --filter "Category=Postgres" | grep -c '^[[:space:]]*aberaTech\.' || true)" && \
    report="$(find aberaTech.Server.Tests/TestResults -name 'coverage.cobertura.xml' | head -1)" && \
    /gate/check-server-tests.sh /tmp/servertest.log "$report" "$deferred" "$SERVER_COVERAGE_MIN"

# Publish .NET server
#
# ReadyToRun (the csproj turns it on) compiles for one runtime identifier, and
# that has to be the one the final stage runs on. TARGETARCH is BuildKit's name
# for the platform this image is being built for, the same value that picked
# the aspnet base above, so the two cannot disagree: amd64 in CI and on the
# container app, arm64 on an Apple laptop. The base is glibc (resolute), hence
# linux- rather than linux-musl-. Framework-dependent still: the runtime comes
# from the base image, as before.
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
ARG TARGETARCH
RUN case "$TARGETARCH" in \
      amd64) rid=linux-x64 ;; \
      arm64) rid=linux-arm64 ;; \
      *) echo "no ReadyToRun runtime identifier for TARGETARCH='$TARGETARCH'" >&2; exit 1 ;; \
    esac && \
    dotnet publish "aberaTech.Server/aberaTech.Server.csproj" \
    -c $BUILD_CONFIGURATION -o /app/publish -p:PublishRuntime="$rid" \
    -p:SkipClientProject=true -p:RestoreLockedMode=true /p:UseAppHost=false

# Final production-ready stage
FROM base AS final
WORKDIR /app

ARG IN_DOCKER
ENV IN_DOCKER=$IN_DOCKER

# Copy the .NET publish output, owned by the user the server runs as.
#
# Without the --chown, the mode travels from the build context: a developer
# whose umask is 007 (the dev box's default) checks out appsettings.json as
# rw-rw----, dotnet publish carries that through, and the image starts as
# APP_UID against a file it cannot read. The container exits 139 and the
# e2e suite reports the app as down. Ownership is the fix rather than a
# chmod: the image should not care what umask built it.
COPY --from=publish --chown=$APP_UID:$APP_UID /app/publish .

# Copy the React app build output into the server's wwwroot folder (COPY
# creates the directory; chiseled images have no shell for RUN steps).
COPY --from=clientbuild --chown=$APP_UID:$APP_UID /client/dist /app/wwwroot

# Drop privileges. The aspnet image ships an app user (APP_UID) for exactly
# this; port 8080 needs no root to bind.
USER $APP_UID

# Set the entry point for the .NET backend
ENTRYPOINT ["dotnet", "aberaTech.Server.dll"]
