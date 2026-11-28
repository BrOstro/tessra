#!/usr/bin/env bash
# Installs Tessra with automatic HTTPS on a fresh Ubuntu Droplet.
# Paste into "Add initialization scripts" when creating the Droplet, or run: sudo bash tessra-droplet.sh
# Fill in the values below. Empty values are asked for when run from a terminal.

DOMAIN=""
GHCR_TOKEN=""
ACME_EMAIL=""

SPACES_REGION=""
SPACES_BUCKET=""
SPACES_KEY=""
SPACES_SECRET=""

# Daily backups into /opt/tessra/backups, keeping this many. 0 turns them off.
BACKUP_KEEP="7"

TESSRA_IMAGE="ghcr.io/brostro/tessra:latest"
GHCR_USER="brostro"
TESSRA_DIR="/opt/tessra"

set -euo pipefail
exec > >(tee -a /var/log/tessra-install.log) 2>&1

ask() {
  local var=$1 prompt=$2
  if [ -z "${!var}" ] && [ -t 0 ]; then
    read -r -p "$prompt" "${var?}"
  fi
}

ask DOMAIN "Domain for Tessra (e.g. files.example.com): "
[ -n "$DOMAIN" ] || { echo "DOMAIN is required." >&2; exit 1; }

export DEBIAN_FRONTEND=noninteractive
if ! command -v docker >/dev/null; then
  curl -fsSL https://get.docker.com | sh
fi

if command -v ufw >/dev/null; then
  ufw allow OpenSSH
  ufw allow 80/tcp
  ufw allow 443/tcp
  ufw allow 443/udp
  ufw --force enable
fi

if [ -n "$GHCR_TOKEN" ]; then
  echo "$GHCR_TOKEN" | docker login ghcr.io -u "$GHCR_USER" --password-stdin
fi

mkdir -p "$TESSRA_DIR/backups"
cd "$TESSRA_DIR"
# The container runs as UID 1654.
chown 1654 backups
chmod 700 backups

if [ ! -f .env ]; then
  umask 077
  {
    echo "Tessra__BaseUrl=https://$DOMAIN"
    if [ -n "$SPACES_BUCKET" ]; then
      echo "Tessra__Storage__Provider=s3"
      echo "Tessra__Storage__S3__ServiceUrl=https://$SPACES_REGION.digitaloceanspaces.com"
      echo "Tessra__Storage__S3__Bucket=$SPACES_BUCKET"
      echo "Tessra__Storage__S3__AccessKey=$SPACES_KEY"
      echo "Tessra__Storage__S3__SecretKey=$SPACES_SECRET"
      echo "Tessra__Storage__S3__ForcePathStyle=false"
      echo "Tessra__Storage__S3__ConditionalWrites=false"
    fi
  } > .env
  umask 022
fi

{
  if [ -n "$ACME_EMAIL" ]; then
    printf '{\n\temail %s\n}\n\n' "$ACME_EMAIL"
  fi
  cat <<EOF
$DOMAIN {
	encode zstd gzip
	header Strict-Transport-Security "max-age=31536000"
	reverse_proxy tessra:8080
}
EOF
} > Caddyfile

cat > compose.yaml <<EOF
services:
  tessra:
    image: $TESSRA_IMAGE
    restart: unless-stopped
    env_file: .env
    environment:
      ASPNETCORE_FORWARDEDHEADERS_ENABLED: "true"
    volumes:
      - tessra-data:/data
      - ./backups:/backups

  caddy:
    image: caddy:2.10
    restart: unless-stopped
    ports:
      - "80:80"
      - "443:443"
      - "443:443/udp"
    volumes:
      - ./Caddyfile:/etc/caddy/Caddyfile:ro
      - caddy-data:/data
      - caddy-config:/config
    depends_on:
      - tessra

volumes:
  tessra-data:
  caddy-data:
  caddy-config:
EOF

docker compose pull
docker compose up -d

probe() { docker compose exec -T caddy wget -qO- "http://tessra:8080$1" 2>/dev/null; }
for _ in $(seq 1 90); do
  probe /health/ready >/dev/null && break
  sleep 2
done

if probe /api/v1/setup | grep -q '"required":true'; then
  secret=$(docker compose exec -T tessra cat /data/bootstrap-secret)
  step2="Open https://$DOMAIN and create the administrator with this one-time setup secret:

   $secret"
elif probe /health/ready >/dev/null; then
  step2="Setup is already complete. Sign in at https://$DOMAIN."
else
  step2="Tessra has not started yet. Check: cd $TESSRA_DIR && docker compose logs tessra"
fi

if [ "$BACKUP_KEEP" -gt 0 ] 2>/dev/null; then
  cat > /etc/cron.d/tessra-backup <<EOF
30 3 * * * root cd $TESSRA_DIR && docker compose exec -T tessra dotnet Tessra.Api.dll admin backup /backups/ --keep $BACKUP_KEEP >> /var/log/tessra-backup.log 2>&1
EOF
  backups="Backups run daily at 03:30 UTC into $TESSRA_DIR/backups (the newest $BACKUP_KEEP are kept). Copy them off the Droplet too."
else
  rm -f /etc/cron.d/tessra-backup
  backups="Daily backups are off."
fi

ip=$(curl -fsS --max-time 5 http://169.254.169.254/metadata/v1/interfaces/public/0/ipv4/address 2>/dev/null || hostname -I | awk '{print $1}')

umask 077
cat > /root/tessra-setup.txt <<EOF
Tessra is installed in $TESSRA_DIR for https://$DOMAIN

1. Point an A record for $DOMAIN at $ip. HTTPS starts working a minute after DNS resolves.
2. $step2

$backups

Update later with: cd $TESSRA_DIR && docker compose pull && docker compose up -d
EOF

cat /root/tessra-setup.txt
