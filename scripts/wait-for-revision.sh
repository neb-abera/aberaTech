#!/usr/bin/env bash
#
# wait-for-revision.sh <image>: wait until the site's newest revision runs
# <image> and takes the traffic. The deploy workflow runs it after `az
# containerapp update` and before the edge cache purge.
#
# `az containerapp update` returns when Azure has accepted the new revision.
# The app is in single revision mode: the previous revision keeps all the
# traffic until the new one is ready, and Azure deactivates it then. A new
# revision reads Provisioned while its first replica is still starting
# (running state Activating). On 2026-12-31 the wait passed at that point.
# The purge ran, the smoke test fetched / and /fitness from the previous
# revision 10 s later, and the edge cached the previous release again.
#
# So three things must hold before this script passes:
#   1. the newest active revision is Provisioned on <image>,
#   2. the app names that revision as its latest ready revision,
#   3. it is the only active revision, which means the previous one has
#      handed over the traffic.
#
# The running state is matched only against the states that mean broken.
# The states that mean fine are a list Azure adds to: a revision that served
# as RunningAtMaxScale once failed a check for the literal Running.
#
#   scripts/wait-for-revision.sh --self-test   runs this script against a
#   stubbed az and checks each of the three conditions, a failed revision,
#   a wrong image, and a handover in the middle of the wait.

set -euo pipefail

APP="${CONTAINER_APP_NAME:-aberatechserver-app-202412211749}"
GROUP="${CONTAINER_APP_RESOURCE_GROUP_NAME:-aberatechserver-app-202412211749ResourceGroup}"
ATTEMPTS="${REVISION_WAIT_ATTEMPTS:-40}"
PAUSE="${REVISION_WAIT_SECONDS:-15}"

# One scalar per query. A single tab-separated row loses its shape when a
# field is empty, and every field is empty for a revision's first seconds.
revisions() {
  az containerapp revision list --name "$APP" --resource-group "$GROUP" \
    --query "$1" --output tsv 2> /dev/null || true
}

field() {
  az containerapp revision show --name "$APP" --resource-group "$GROUP" \
    --revision "$1" --query "$2" --output tsv 2> /dev/null || true
}

wait_for() {
  local expected="$1" attempt name state running image active ready
  for attempt in $(seq 1 "$ATTEMPTS"); do
    name=$(revisions "sort_by([?properties.active], &properties.createdTime)[-1].name")
    if [ -z "$name" ]; then
      echo "attempt ${attempt}: no active revision yet"
      sleep "$PAUSE"
      continue
    fi

    state=$(field "$name" "properties.provisioningState")
    running=$(field "$name" "properties.runningState")
    image=$(field "$name" "properties.template.containers[0].image")
    active=$(revisions "length([?properties.active])")
    ready=$(az containerapp show --name "$APP" --resource-group "$GROUP" \
      --query properties.latestReadyRevisionName --output tsv 2> /dev/null || true)

    echo "attempt ${attempt}: ${name} provisioning=${state:-?} running=${running:-?} active revisions=${active:-?} latest ready=${ready:-?}"
    echo "  image=${image:-?}"

    # Unreadable is not wrong. A revision reports nothing for its first
    # seconds, and an empty image is a not-yet.
    if [ -n "$image" ] && [ "$image" != "$expected" ]; then
      echo "::error::Newest active revision runs ${image}, not the image this run pushed (${expected})."
      return 1
    fi

    case "$state:$running" in
      Failed:* | *:Failed | *:Degraded | *:Stopped)
        echo "::error::Revision ${name} is ${state}/${running}."
        az containerapp logs show --name "$APP" --resource-group "$GROUP" \
          --revision "$name" --tail 60 --type console || true
        return 1
        ;;
    esac

    if [ "$state" = Provisioned ] && [ "$image" = "$expected" ] \
      && [ "$ready" = "$name" ] && [ "$active" = 1 ]; then
      echo "Revision ${name} runs the image this run pushed and is the only active revision (${running:-state unreported})."
      return 0
    fi

    sleep "$PAUSE"
  done

  echo "::error::No revision on ${expected} was ready and alone on the traffic within $((ATTEMPTS * PAUSE)) s. Last read: ${name:-no revision} provisioning=${state:-?} running=${running:-?} active revisions=${active:-?} latest ready=${ready:-?}."
  return 1
}

self_test() {
  local dir failed=0 code
  dir=$(mktemp -d)
  # shellcheck disable=SC2064 # expand now: the directory name is fixed
  trap "rm -rf '$dir'" EXIT
  mkdir "$dir/bin"
  # az: every call is logged. STUB_STATE, STUB_RUNNING, and STUB_IMAGE are
  # the newest revision's fields. STUB_ACTIVE is the count of active
  # revisions and STUB_READY the app's latest ready revision. Each takes one
  # value per attempt, separated by commas, and the last value repeats.
  cat > "$dir/bin/az" <<'STUB'
#!/usr/bin/env bash
printf '%s\n' "$*" >> "$STUB_LOG"
attempt=$(grep -c 'createdTime' "$STUB_LOG")
pick() {
  local IFS=, values
  read -r -a values <<< "$1"
  if [ "$attempt" -le "${#values[@]}" ]; then echo "${values[$((attempt - 1))]}"; else echo "${values[-1]}"; fi
}
case "$1 $2 $3" in
  "containerapp revision list")
    if [[ " $* " == *"length("* ]]; then pick "$STUB_ACTIVE"; else echo site--r2; fi ;;
  "containerapp revision show")
    if [[ " $* " == *" properties.provisioningState "* ]]; then pick "$STUB_STATE"
    elif [[ " $* " == *" properties.runningState "* ]]; then pick "$STUB_RUNNING"
    else echo "$STUB_IMAGE"; fi ;;
  "containerapp show --name")
    pick "$STUB_READY" ;;
esac
exit 0
STUB
  chmod +x "$dir/bin/az"
  run() {
    : > "$dir/log"
    code=0
    env PATH="$dir/bin:$PATH" STUB_LOG="$dir/log" REVISION_WAIT_ATTEMPTS=3 REVISION_WAIT_SECONDS=0 \
      STUB_IMAGE=example.azurecr.io/site:abc "$@" \
      "$0" example.azurecr.io/site:abc > "$dir/out" 2>&1 || code=$?
  }
  check() { if "${@:2}"; then echo "self-test: ok: $1"; else echo "self-test FAILED: $1" >&2; cat "$dir/out" >&2; failed=1; fi; }

  run STUB_STATE=Provisioned STUB_RUNNING=RunningAtMaxScale STUB_ACTIVE=1 STUB_READY=site--r2
  check "a ready revision that is alone on the traffic passes (exit $code)" [ "$code" -eq 0 ]
  check "on the first attempt" bash -c "! grep -q 'attempt 2' '$dir/out'"

  # The deploy of 2026-12-31: Provisioned on the right image, first replica
  # still starting, previous revision still active and still serving.
  run STUB_STATE=Provisioned STUB_RUNNING=Activating STUB_ACTIVE=2 STUB_READY=site--r1
  check "a provisioned revision whose predecessor still serves does not pass (exit $code)" [ "$code" -eq 1 ]
  check "and the error names what was read last" grep -q 'active revisions=2 latest ready=site--r1' "$dir/out"

  run STUB_STATE=Provisioned STUB_RUNNING=Running STUB_ACTIVE=2 STUB_READY=site--r2
  check "two active revisions do not pass, even with the new one ready (exit $code)" [ "$code" -eq 1 ]

  run STUB_STATE=Provisioned STUB_RUNNING=Running STUB_ACTIVE=1 STUB_READY=site--r1
  check "a revision the app does not name as ready does not pass (exit $code)" [ "$code" -eq 1 ]

  run STUB_STATE=Provisioned STUB_RUNNING=Activating,Running STUB_ACTIVE=2,1 STUB_READY=site--r1,site--r2
  check "a handover on the second attempt passes (exit $code)" [ "$code" -eq 0 ]
  check "on the second attempt, not the first" bash -c "grep -q 'attempt 2' '$dir/out' && ! grep -q 'attempt 3' '$dir/out'"

  run STUB_STATE=Provisioning,Failed STUB_RUNNING=Activating,Failed STUB_ACTIVE=2 STUB_READY=site--r1
  check "a failed revision fails the deploy (exit $code)" [ "$code" -eq 1 ]
  check "with its console log asked for" grep -q '^containerapp logs show ' "$dir/log"

  run STUB_IMAGE=example.azurecr.io/site:old STUB_STATE=Provisioned STUB_RUNNING=Running STUB_ACTIVE=1 STUB_READY=site--r2
  check "a revision on another image fails the deploy (exit $code)" [ "$code" -eq 1 ]
  check "without waiting" bash -c "! grep -q 'attempt 2' '$dir/out'"

  return "$failed"
}

if [ "${1:-}" = --self-test ]; then
  self_test
  exit $?
fi
if [ $# -ne 1 ]; then
  echo "usage: $0 <registry>/<image>:<tag> | --self-test" >&2
  exit 2
fi
wait_for "$1"
