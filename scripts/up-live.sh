#!/usr/bin/env bash
# The local site on the owner's real Notion, for a preview that shows what
# production will show. The token is the "abera.tech local preview" Notion
# connection: read content only, no user information, shared with the same
# six pages as production's "abera.tech playbook" connection. It is a key
# of its own, so the production key never leaves the container app. It
# lives in ~/.config/aberatech/notion-preview-token or in
# NOTION_PREVIEW_TOKEN. The page ids are plain settings, read from the
# production container app with the Azure CLI. Compose gets both in this
# process's environment only, with compose.live.yaml laid over compose.yaml.
#
# /fitness reads the production `fitness` database live, read only, as the
# role abera-preview-reader (aberaTech.Postgres/Sql/preview-reader.sql): it can
# SELECT and nothing else, and every transaction is read only. The login is
# whoever `az` is signed in as, the Entra administrator. The password is that
# user's Entra token, written to a pgpass file outside the repository and
# mounted into the container, and rewritten every 2 minutes by a background
# loop while the app runs. az hands back its cached token until about 5
# minutes before it expires, so a token can have 20 minutes left when it is
# written. A 45-minute loop let the local site fail on an expired token.
# No key leaves Azure. A write on the local site is refused by Postgres.
# The server admits only Azure's addresses, so this machine gets a standing
# firewall rule named after it, moved to its current address on every run.
#
# LIVE_FITNESS=copy reads a copy instead: pg_dump as the same role into the
# local database `fitness_live`, made fresh on every run. Use it on a branch
# that adds a fitness migration, which production does not have yet, or to
# try a change that writes. `make up` keeps its own `fitness` either way.
set -euo pipefail

app="${LIVE_APP:-aberatechserver-app-202412211749}"
group="${LIVE_GROUP:-aberatechserver-app-202412211749ResourceGroup}"
token_file="${NOTION_PREVIEW_TOKEN_FILE:-$HOME/.config/aberatech/notion-preview-token}"

setting() {
  az containerapp show -n "$app" -g "$group" \
    --query "properties.template.containers[0].env[?name=='$1'].value | [0]" -o tsv
}

# The goals workbook. Where this machine syncs OneDrive, that copy: Windows
# under the user profile, macOS under ~/Library/CloudStorage. Elsewhere, the
# box included, production's copy: GET /api/fitness/goals/workbook.xlsx with
# the digest key, read from the container app's secrets. Production holds the
# one OneDrive grant, and a refresh on another machine would rotate its
# refresh token away. The file is written outside the repository and mounted
# read only. Nothing writes back. With neither, up-live stops: the fixture is
# never served under the live name. On 2026-12-19 a preview on the box showed
# the fixture's Baseline 15% body fat, while production read 26.6%.
fixture="aberaTech.Server.Tests/Fitness/Fixtures/goals.xlsx"
site="${LIVE_SITE:-https://abera.tech}"

fetch_goals() {
  local out="$1" key tmp
  key="$(az containerapp secret show -n "$app" -g "$group" --secret-name fitness-digest-key --query value -o tsv)" || return 1
  if [ -z "$key" ]; then
    echo "up-live: production has no fitness-digest-key secret" >&2
    return 1
  fi
  mkdir -p "$(dirname "$out")"
  tmp="$(mktemp "$(dirname "$out")/.goals.XXXXXX")"
  # The key goes on stdin, never on a command line another process can read.
  if ! printf 'Authorization: Bearer %s\n' "$key" |
    curl -fsS --retry 3 --max-time 30 -H @- -o "$tmp" "$site/api/fitness/goals/workbook.xlsx"; then
    rm -f "$tmp"
    echo "up-live: $site would not give the goals workbook" >&2
    return 1
  fi
  chmod 640 "$tmp"
  mv -f "$tmp" "$out"
}

# Sets LIVE_GOALS_WORKBOOK to the owner's real workbook, or fails.
resolve_goals() {
  local candidate fetched
  if [ -z "${LIVE_GOALS_WORKBOOK:-}" ]; then
    for candidate in \
      "$HOME/OneDrive/Documents/physical fitness/physical fitness goals.xlsx" \
      "$HOME"/Library/CloudStorage/OneDrive*/Documents/"physical fitness"/"physical fitness goals.xlsx"; do
      if [ -r "$candidate" ]; then
        LIVE_GOALS_WORKBOOK="$candidate"
        break
      fi
    done
  fi
  if [ -z "${LIVE_GOALS_WORKBOOK:-}" ]; then
    fetched="${LIVE_GOALS_FETCHED:-$HOME/.config/aberatech/live-goals-$(basename "$PWD" | tr '[:upper:]' '[:lower:]').xlsx}"
    if ! fetch_goals "$fetched"; then
      echo "up-live: no goals workbook. Sync OneDrive here, set LIVE_GOALS_WORKBOOK, or check production's goals route." >&2
      return 1
    fi
    LIVE_GOALS_WORKBOOK="$fetched"
  fi
  if [ ! -r "$LIVE_GOALS_WORKBOOK" ] || [ "$(head -c 2 "$LIVE_GOALS_WORKBOOK")" != "PK" ]; then
    echo "up-live: $LIVE_GOALS_WORKBOOK is not a readable workbook" >&2
    return 1
  fi
  if [ -r "$fixture" ] && cmp -s "$LIVE_GOALS_WORKBOOK" "$fixture"; then
    echo "up-live: $LIVE_GOALS_WORKBOOK is the test fixture, not the owner's workbook" >&2
    return 1
  fi
  if command -v cygpath >/dev/null 2>&1; then
    LIVE_GOALS_WORKBOOK="$(cygpath -m "$LIVE_GOALS_WORKBOOK")"
  fi
  export LIVE_GOALS_WORKBOOK
}

# Proves up-live never serves the fixture: with no OneDrive copy and no
# answer from production it stops, the fixture itself is refused, a fetched
# workbook is used, and compose has no fixture default to fall back to.
self_test() {
  local dir failed=0
  dir="$(mktemp -d)"
  # shellcheck disable=SC2064 # expand now: the directory is this run's
  trap "rm -rf '$dir'" RETURN
  check() {
    if [ "$1" = "$2" ]; then echo "ok   $3"; else echo "FAIL $3: got '$1', want '$2'" >&2; failed=1; fi
  }

  # What resolve_goals settles on for a workbook named or not, with no
  # OneDrive copy: the path it serves, or "stopped".
  resolve_in() {
    local HOME="$dir/home" LIVE_GOALS_FETCHED="$dir/fetched.xlsx" LIVE_GOALS_WORKBOOK="$1"
    if resolve_goals >/dev/null 2>&1; then printf %s "$LIVE_GOALS_WORKBOOK"; else printf stopped; fi
  }

  fetch_goals() { return 1; }
  check "$(resolve_in "")" stopped "no OneDrive copy and no answer from production stops up-live"
  check "$(resolve_in "$fixture")" stopped "the fixture named as the workbook is refused"

  fetch_goals() { cp "$fixture" "$1"; }
  check "$(resolve_in "")" stopped "production answering with the fixture is refused"

  fetch_goals() { printf 'PK real workbook' > "$1"; }
  local want="$dir/fetched.xlsx"
  if command -v cygpath >/dev/null 2>&1; then want="$(cygpath -m "$want")"; fi
  check "$(resolve_in "")" "$want" "a workbook fetched from production is served"

  fetch_goals() { printf '<html>sign in</html>' > "$1"; }
  check "$(resolve_in "")" stopped "a page that is not a workbook is refused"

  if grep -Eq 'LIVE_GOALS_WORKBOOK:-' compose.live.yaml; then
    check fallback none "compose.live.yaml has no fixture default"
  else
    check none none "compose.live.yaml has no fixture default"
  fi

  return "$failed"
}

if [ "${1:-}" = "--self-test" ]; then
  self_test
  exit $?
fi

if [ -n "${NOTION_PREVIEW_TOKEN:-}" ]; then
  LIVE_NOTION_TOKEN="$NOTION_PREVIEW_TOKEN"
elif [ -r "$token_file" ]; then
  LIVE_NOTION_TOKEN="$(tr -d '[:space:]' < "$token_file")"
else
  LIVE_NOTION_TOKEN=""
fi
LIVE_NOTION_PLAYBOOK="$(setting Notion__PlaybookPageId)"
LIVE_NOTION_FITNESS_LESSONS="$(setting Notion__FitnessLessonsPageId)"
LIVE_NOTION_MARKSMANSHIP="$(setting Notion__MarksmanshipPlanPageId)"
LIVE_NOTION_CAREER_PLAN="$(setting Notion__CareerPlanPageId)"
# The Daniels plan is his intervals.icu calendar. Without the key the section
# says it has none, and the rest of the page still works.
LIVE_INTERVALS_ICU_KEY="$(az containerapp secret show -n "$app" -g "$group" --secret-name intervals-icu-api-key --query value -o tsv 2>/dev/null | tr -d '\r\n')" || LIVE_INTERVALS_ICU_KEY=""
export LIVE_INTERVALS_ICU_KEY
export LIVE_NOTION_TOKEN LIVE_NOTION_PLAYBOOK LIVE_NOTION_FITNESS_LESSONS \
  LIVE_NOTION_MARKSMANSHIP LIVE_NOTION_CAREER_PLAN

if [ -z "$LIVE_NOTION_TOKEN" ]; then
  echo "up-live: no preview token. Put the \"abera.tech local preview\" Notion token in $token_file." >&2
  exit 1
fi

read -r -a compose_cmd <<< "${COMPOSE:-docker compose}"
compose=("${compose_cmd[@]}" -f compose.yaml -f compose.live.yaml)
mode="${LIVE_FITNESS:-live}"
pg_group="${LIVE_PG_GROUP:-facewoof-rg}"
pg_server="${LIVE_PG_SERVER:-abera-postgres}"
pg_host="${LIVE_PG_HOST:-$pg_server.postgres.database.azure.com}"
pg_user="${LIVE_PG_USER:-$(az account show --query user.name -o tsv)}"
config_dir="$HOME/.config/aberatech"
worktree="$(basename "$PWD" | tr '[:upper:]' '[:lower:]')"
pgpass="$config_dir/live-pgpass-$worktree"
refresh_pid="$config_dir/live-refresh-$worktree.pid"

# The pgpass file holds one line for the fitness database. The container's
# user reads it through the checkout's group (compose.yaml, group_add).
write_token() {
  local token tmp
  token="$(az account get-access-token --resource-type oss-rdbms --query accessToken -o tsv)"
  if [ -z "$token" ]; then
    echo "up-live: az returned no Postgres access token" >&2
    return 1
  fi
  mkdir -p "$config_dir"
  tmp="$(mktemp "$config_dir/.pgpass.XXXXXX")"
  printf '%s:5432:fitness:%s:%s\n' "$pg_host" "$pg_user" "$token" > "$tmp"
  chmod 640 "$tmp"
  mv -f "$tmp" "$pgpass"
}

if [ "${1:-}" = "--refresh" ]; then
  # The background loop. It stops when this worktree's app stops. It asks
  # compose.yaml alone: compose.live.yaml needs settings this loop does not
  # have, so asking it failed and the loop stopped after its first sleep.
  while sleep "${LIVE_TOKEN_REFRESH_SECONDS:-120}"; do
    [ -n "$("${compose_cmd[@]}" -f compose.yaml ps -q --status running app 2>/dev/null)" ] || exit 0
    write_token || true
  done
  exit 0
fi

case "$mode" in
  live | copy) ;;
  *)
    echo "up-live: LIVE_FITNESS is live or copy, not '$mode'" >&2
    exit 2
    ;;
esac

ip="$(curl -fsS --retry 3 --max-time 10 https://api.ipify.org)"
if ! [[ "$ip" =~ ^[0-9]{1,3}(\.[0-9]{1,3}){3}$ ]]; then
  echo "up-live: no public IPv4 address for this machine: '$ip'" >&2
  exit 1
fi
machine="$(hostname)"
machine="$(printf '%s' "${machine%%.*}" | tr 'A-Z_' 'a-z-' | tr -cd 'a-z0-9-')"
rule="up-live-$machine"
az postgres flexible-server firewall-rule create -g "$pg_group" --server-name "$pg_server" \
  --name "$rule" --start-ip-address "$ip" --end-ip-address "$ip" --output none
echo "up-live: firewall rule $rule admits $ip"

resolve_goals || exit 1
echo "up-live: goals from $LIVE_GOALS_WORKBOOK, read only"

write_token
# Compose reads compose.live.yaml whole on every call, so the fitness
# settings need a value before the db starts. The real one follows.
export LIVE_PGPASS="$pgpass" LIVE_FITNESS_CONNECTION=pending LIVE_MIGRATE_ON_START=true

"${compose[@]}" stop app >/dev/null 2>&1 || true
"${compose[@]}" up -d --wait db

if [ "$mode" = copy ]; then
  # The local db container runs both tools: pg_dump against production,
  # pg_restore into its own socket.
  "${compose[@]}" exec -T db dropdb -U scheduling --if-exists fitness_live
  "${compose[@]}" exec -T db createdb -U scheduling fitness_live
  # shellcheck disable=SC2016 # the inner shell expands these, in the db container
  LIVE_PG_TOKEN="$(cut -d: -f5- "$pgpass")" \
    "${compose[@]}" exec -T -e LIVE_PG_TOKEN -e PG_HOST="$pg_host" -e PG_USER="$pg_user" db sh -euo pipefail -c '
    PGPASSWORD="$LIVE_PG_TOKEN" PGOPTIONS="-c default_transaction_read_only=on" \
      pg_dump "host=$PG_HOST port=5432 dbname=fitness user=$PG_USER sslmode=require" \
        --role=abera-preview-reader --no-owner --no-privileges --format=custom \
    | pg_restore -U scheduling -d fitness_live --no-owner --no-privileges --exit-on-error
  '
  echo "up-live: production fitness copied into fitness_live"
  export LIVE_FITNESS_CONNECTION="Host=db;Port=5432;Database=fitness_live;Username=scheduling;Password=scheduling"
  export LIVE_MIGRATE_ON_START=true
else
  # Production's schema is the owner's to change, so nothing migrates on
  # start. The local scheduling database migrates first, as its owner, with
  # fitness pointed at the local database for that one run.
  "${compose[@]}" build app
  "${compose[@]}" run --rm --no-deps \
    -e ConnectionStrings__Fitness="Host=db;Port=5432;Database=fitness;Username=scheduling;Password=scheduling" \
    app migrate
  export LIVE_FITNESS_CONNECTION="Host=$pg_host;Port=5432;Database=fitness;Username=$pg_user;Passfile=/run/live/pgpass;SSL Mode=Require;Maximum Pool Size=3;Options='-c role=abera-preview-reader -c default_transaction_read_only=on'"
  export LIVE_MIGRATE_ON_START=false
fi

"${compose[@]}" up -d --build --force-recreate --wait app

if [ "$mode" = live ]; then
  if [ -r "$refresh_pid" ]; then kill "$(cat "$refresh_pid")" 2>/dev/null || true; fi
  nohup "$0" --refresh >/dev/null 2>&1 &
  echo $! > "$refresh_pid"
  echo "up-live: /fitness reads production live as abera-preview-reader. The token is rewritten every 2 minutes while the app runs."
fi
