# The browser image `make e2e` runs the suite in. Nothing builds this file:
# the Makefile reads the image from the FROM line, and Dependabot reads the
# same line to bump it. The tag must match @playwright/test in package.json.
# Dependabot bumps both in one pull request (the playwright group in
# .github/dependabot.yml), and scripts/check-playwright-image.sh fails when
# they differ.
FROM mcr.microsoft.com/playwright:v1.66.0-resolute@sha256:b12142793c89073ba625e38174cb5b5b3229b67ab03748cba8e304acf352029b AS e2e
