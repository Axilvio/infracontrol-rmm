#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ -f .env ]]; then echo '.env already exists'; exit 0; fi
umask 077
rand(){ openssl rand -base64 "$1" | tr -d '\n'; }
cat > .env <<EOT
POSTGRES_PASSWORD=$(rand 32)
JWT_KEY=$(rand 48)
AGENT_ENROLLMENT_TOKEN=$(rand 32)
RELAY_ENROLLMENT_TOKEN=$(rand 32)
ADMIN_USERNAME=admin
ADMIN_PASSWORD=$(rand 24)
NOTIFICATION_MASTER_KEY=$(rand 32)
EOT
chmod 600 .env
echo 'Created .env. Save ADMIN_PASSWORD, AGENT_ENROLLMENT_TOKEN and RELAY_ENROLLMENT_TOKEN securely.'
