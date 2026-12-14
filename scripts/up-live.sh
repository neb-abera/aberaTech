#!/usr/bin/env bash
# The local site on the owner's real Notion, for a preview that shows what
# production will show. Reads the token and the page ids from the
# production container app with the Azure CLI, passes them to compose in
# this process's environment only, and starts the site with
# compose.live.yaml laid over compose.yaml.
set -euo pipefail

app="${LIVE_APP:-aberatechserver-app-202412211749}"
group="${LIVE_GROUP:-aberatechserver-app-202412211749ResourceGroup}"

setting() {
  az containerapp show -n "$app" -g "$group" \
    --query "properties.template.containers[0].env[?name=='$1'].value | [0]" -o tsv
}

LIVE_NOTION_TOKEN="$(az containerapp secret show -n "$app" -g "$group" \
  --secret-name notion-token --query value -o tsv)"
LIVE_NOTION_PLAYBOOK="$(setting Notion__PlaybookPageId)"
LIVE_NOTION_FITNESS_LESSONS="$(setting Notion__FitnessLessonsPageId)"
LIVE_NOTION_MARKSMANSHIP="$(setting Notion__MarksmanshipPlanPageId)"
LIVE_NOTION_TRAINING_PLAN="$(setting Notion__TrainingPlanPageId)"
LIVE_NOTION_CAREER_PLAN="$(setting Notion__CareerPlanPageId)"
export LIVE_NOTION_TOKEN LIVE_NOTION_PLAYBOOK LIVE_NOTION_FITNESS_LESSONS \
  LIVE_NOTION_MARKSMANSHIP LIVE_NOTION_TRAINING_PLAN LIVE_NOTION_CAREER_PLAN

if [ -z "$LIVE_NOTION_TOKEN" ]; then
  echo "up-live: no notion-token on $app. Sign in with az login." >&2
  exit 1
fi

exec ${COMPOSE:-docker compose} -f compose.yaml -f compose.live.yaml up -d --build --wait app
