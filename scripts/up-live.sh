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
set -euo pipefail

app="${LIVE_APP:-aberatechserver-app-202412211749}"
group="${LIVE_GROUP:-aberatechserver-app-202412211749ResourceGroup}"
token_file="${NOTION_PREVIEW_TOKEN_FILE:-$HOME/.config/aberatech/notion-preview-token}"

setting() {
  az containerapp show -n "$app" -g "$group" \
    --query "properties.template.containers[0].env[?name=='$1'].value | [0]" -o tsv
}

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
LIVE_NOTION_TRAINING_PLAN="$(setting Notion__TrainingPlanPageId)"
LIVE_NOTION_CAREER_PLAN="$(setting Notion__CareerPlanPageId)"
export LIVE_NOTION_TOKEN LIVE_NOTION_PLAYBOOK LIVE_NOTION_FITNESS_LESSONS \
  LIVE_NOTION_MARKSMANSHIP LIVE_NOTION_TRAINING_PLAN LIVE_NOTION_CAREER_PLAN

if [ -z "$LIVE_NOTION_TOKEN" ]; then
  echo "up-live: no preview token. Put the \"abera.tech local preview\" Notion token in $token_file." >&2
  exit 1
fi

exec ${COMPOSE:-docker compose} -f compose.yaml -f compose.live.yaml up -d --build --force-recreate --wait app
