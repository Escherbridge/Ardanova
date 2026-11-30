#!/bin/sh
# Container entrypoint: apply pending Prisma migrations, then serve. See prisma/migrations/README.md §Deploys.
set -eu

PRISMA_CLI="${PRISMA_CLI:-/opt/prisma-cli/node_modules/prisma/build/index.js}"
SERVER_ENTRY="${SERVER_ENTRY:-server.js}"

# A failed migration exits non-zero here, so the server never listens and the deploy fails its healthcheck.
node "$PRISMA_CLI" migrate deploy --schema ./prisma/schema.prisma

exec node "$SERVER_ENTRY"
