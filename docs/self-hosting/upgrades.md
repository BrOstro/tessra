# Upgrades

Tessra never updates itself. When a new image starts, it applies any database migrations before serving requests. Migrations only move forward: an older image cannot open a database that a newer one has migrated.

## Upgrade

1. Read the release notes for anything that needs action.
2. Back up and check the backup:

   ```bash
   docker compose exec tessra dotnet Tessra.Api.dll admin backup /backups/
   docker compose exec tessra dotnet Tessra.Api.dll admin verify-backup /backups/<file>
   ```

3. Note the image you are running now, so you can go back: `docker compose images tessra`.
4. Change the image tag in `compose.yaml` (or keep `latest`), then:

   ```bash
   docker compose pull
   docker compose up -d
   docker compose ps          # wait for "healthy"
   docker compose logs tessra --since 5m
   ```

5. Sign in, open a file, and upload a test screenshot from ShareX.

Only one Tessra server can use a data directory at a time. If the new container fails to start with "Another Tessra process is using the data directory", the old one is still running; `docker compose up -d` normally replaces it.

## Roll back

If the new version does not work:

1. Stop it: `docker compose stop tessra`.
2. Set the image back to the previous tag.
3. If the new version migrated the database, the old version will not open it. Restore the backup from step 2 with the old image:

   ```bash
   docker compose run --rm tessra admin restore /backups/<file> --force
   docker compose up -d
   ```

Anything uploaded between the backup and the rollback is lost from the database, so roll back soon or copy those files out first.

## Supported upgrade paths

Before 0.1 is tagged, only upgrading from the previous `main` build is tested. From 0.1 on, each release's notes will list the versions it upgrades from.
