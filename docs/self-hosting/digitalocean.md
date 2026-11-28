# DigitalOcean

[`deployments/digitalocean/tessra-droplet.sh`](../../deployments/digitalocean/tessra-droplet.sh) turns a fresh Ubuntu Droplet into a Tessra server: Docker, Tessra, Caddy with automatic HTTPS, a firewall that allows only ports 22, 80 and 443, and daily backups.

## Install

1. Create a Droplet with Ubuntu 24.04. The smallest plan is enough to start.
2. Under **Advanced options › Add initialization scripts**, paste the whole script and fill in `DOMAIN` at the top. Optionally set `ACME_EMAIL` for certificate expiry notices.
3. Point an A record for the domain at the Droplet's IP.
4. After a few minutes, open the Droplet's **Console** and run `cat /root/tessra-setup.txt`. It has the one-time setup secret. Open your domain and create the administrator.

You can also run the script over SSH (`sudo bash tessra-droplet.sh`); it asks for anything left blank. Running it again keeps your data and settings. The install log is `/var/log/tessra-install.log`.

## Files on DigitalOcean Spaces

To store files in Spaces instead of on the Droplet's disk, create a bucket and a Spaces access key, then fill in the four `SPACES_` values before the first run. The script writes them into `/opt/tessra/.env`.

## Layout

| Path | Contents |
| --- | --- |
| `/opt/tessra/compose.yaml` | Tessra and Caddy |
| `/opt/tessra/.env` | Tessra settings, including Spaces credentials (readable by root only) |
| `/opt/tessra/Caddyfile` | HTTPS and proxy settings |
| `/opt/tessra/backups/` | Daily backups |
| Docker volume `tessra_tessra-data` | Tessra's `/data` |

## Backups

The script installs `/etc/cron.d/tessra-backup`, which runs a [backup](backup-restore.md) at 03:30 UTC every day into `/opt/tessra/backups` and keeps the newest 7 (`BACKUP_KEEP` at the top of the script; `0` turns it off). The log is `/var/log/tessra-backup.log`.

Those backups are on the Droplet's own disk, so they cover mistakes and corruption but not losing the Droplet. Also copy them elsewhere (see [Off-site copies](backup-restore.md#off-site-copies-and-encryption)), or at least enable Droplet backups, which snapshot the whole disk including `/opt/tessra/backups`. With Spaces storage, the backups include the files from the bucket too.

To restore on the same Droplet:

```bash
cd /opt/tessra
docker compose stop tessra
docker compose run --rm tessra admin restore /backups/tessra-backup-<time>.tar --force
docker compose up -d
```

To move to a new Droplet, create it with the script and the same `DOMAIN`, skip the setup step, then follow [Move to a new server](backup-restore.md#move-to-a-new-server).

## Updates

```bash
cd /opt/tessra && docker compose pull && docker compose up -d
```

See [Upgrades](upgrades.md) before updating an installation you rely on.
