# Tessra

> Your files. Your infrastructure. Your workflows.

Tessra is an open-source, self-hosted file hosting, sharing and automation platform. ShareX is its first-class client. **Status: working toward 0.1. Not for real use yet.** See [`PROJECT.md`](PROJECT.md) for the specification and [`docs/spike-0.0.md`](docs/spike-0.0.md) for what the spike proved.

## Layout

```text
backend/Tessra.Api     ASP.NET Core (.NET 10) API, storage, auth, share pages
backend/Tessra.Tests   xUnit integration tests (real SQLite + local storage)
frontend/              Nuxt 4 SPA dashboard (Nuxt UI)
deployments/           ShareX template, dev S3 config, DigitalOcean installer
docs/adr/              Architecture decision records
```

## Run it (Docker)

```bash
cp .env.example .env
docker compose up --build
```

On first start Tessra has no account. It writes a one-time bootstrap secret to `/data/bootstrap-secret` (readable only by the Tessra user) and logs where it is. Read it, open http://localhost:8080, and create the administrator:

```bash
docker compose exec tessra cat /data/bootstrap-secret
```

The file is deleted once setup completes, and setup cannot run again. To supply your own secret instead, set `Tessra__BootstrapSecret` or point `Tessra__BootstrapSecretFile` at a Docker secret.

### API tokens

ShareX, curl and scripts use API tokens. Each token is shown once, stored only as a hash, and limited to the scopes you grant: `upload:create`, `files:read`, `files:write`, `shares:create`. Uploads get a public share link only when the token has `shares:create`. Revoking a token takes effect on its next request.

Create and revoke tokens under **Settings › API tokens**. The last step of first-run setup also offers to create a ShareX token. The API is `GET`/`POST /api/v1/tokens` and `DELETE /api/v1/tokens/{id}`, and only a signed-in browser session can use it, never a token.

### Account recovery

If you lose the administrator password, reset it on the server. This prints a new password, clears any lockout and signs out existing sessions:

```bash
docker compose exec tessra dotnet Tessra.Api.dll admin reset-password <user name>
```

### ShareX

1. In **Settings › API tokens**, create a token (the defaults are right for ShareX) and click **Download ShareX config**. The file already has your base URL and the token. To build one by hand instead, start from `deployments/sharex/tessra.sxcu`.
2. Double-click the file to import it into ShareX. Under Destinations, set the image, text and file uploaders to the custom ones and select "Tessra" in Custom uploader settings. Make sure After capture tasks includes "Upload image to host".
3. Capture something. The clipboard gets the raw link. ShareX's history keeps the deletion link, which opens a confirmation page.

Treat the `.sxcu` as a secret: it contains your token.

Upload with curl:

```bash
curl -H "Authorization: Bearer $TOKEN" -F "file=@screenshot.png" http://localhost:8080/api/v1/uploads
```

### Files and shares API

With a token (or the signed-in dashboard):

| Request | Scope | Does |
| --- | --- | --- |
| `GET /api/v1/files`, `GET /api/v1/files/{id}` | `files:read` | List files, or one file with its revision and shares |
| `PATCH /api/v1/files/{id}` with `{"name", "revision"}` | `files:write` | Rename. A stale `revision` gets `409`. Share links don't change |
| `DELETE /api/v1/files/{id}` | `files:write` | Delete the file and revoke its links |
| `GET /api/v1/files/{id}/shares` | `files:read` | List the file's share links |
| `POST /api/v1/files/{id}/shares` with optional `{"expiresAt"}` | `shares:create` | Create another share link |
| `DELETE /api/v1/shares/{id}` | `shares:create` | Revoke a share link |

If Tessra stops mid-upload, the partial upload is cleaned up on a later run (every 15 minutes by default) once it is older than `Tessra__Cleanup__PendingUploadGrace` (default `1.00:00:00`, one day). See `docs/adr/0007-upload-reservation-and-reconciliation.md`.

## Deploy on DigitalOcean

[`deployments/digitalocean/tessra-droplet.sh`](deployments/digitalocean/tessra-droplet.sh) sets up a fresh Droplet with Docker, Tessra and Caddy (automatic HTTPS), opens ports 22, 80 and 443, and generates the setup secret. CI publishes the image to `ghcr.io/brostro/tessra` on every push to `main`.

1. Create a Droplet: Ubuntu 24.04, the smallest plan is enough. Under **Advanced options > Add initialization scripts**, paste the whole script and fill in `DOMAIN` at the top.
2. Point an A record for your domain at the Droplet's IP.
3. After a few minutes, open the Droplet's **Console** in the DigitalOcean dashboard and run `cat /root/tessra-setup.txt`. It has the one-time setup secret. Open your domain and create the administrator.

If the image is private, also set `GHCR_TOKEN` to a GitHub token (classic) with only `read:packages`.

You can also run the script over SSH instead (`sudo bash tessra-droplet.sh`); it asks for anything left blank. Running it again keeps your data and settings. The install lives in `/opt/tessra`; update with `cd /opt/tessra && docker compose pull && docker compose up -d`.

To store files in DigitalOcean Spaces, create a bucket and a Spaces access key, then also fill in the four `SPACES_` values. Without them, files are kept on the Droplet's disk; enable Droplet backups to protect them.

## Develop

Requirements: .NET SDK 10.0.4xx, Node 24, pnpm 11.

```bash
# API on :5080 (Development environment)
cd backend/Tessra.Api
dotnet run
# First run: complete setup with the secret in .data/bootstrap-secret

# SPA on :3000, proxying /api, /s/, /d/ and /health to :5080
cd frontend && pnpm install && pnpm dev
```

Use http://localhost:3000 in development; it is the configured base URL, so cookies and CSRF origin checks behave as in production.

To serve the built SPA from the API on one origin without Docker, run `pnpm generate`, copy `frontend/.output/public/*` into `backend/Tessra.Api/wwwroot/` (gitignored), and start the API with `Tessra__BaseUrl=http://localhost:5080`. Then open http://localhost:5080.

### Database migrations

The schema is a versioned EF Core migration history in `backend/Tessra.Api/Data/Migrations`, applied at startup before the app serves requests. After changing the model, add a migration and commit it; a test fails if the model and migrations drift apart.

```bash
dotnet tool restore
dotnet ef migrations add <Name> --project backend/Tessra.Api --output-dir Data/Migrations
```

Databases created by the 0.0 spike have no migration history and are refused at startup. Delete the data directory's `db` and `blobs` folders to start fresh.

Checks:

```bash
dotnet test Tessra.slnx
cd frontend && pnpm typecheck && pnpm generate
```

### Testing S3 locally

```bash
cp deployments/dev/seaweedfs-s3.json.example deployments/dev/seaweedfs-s3.json   # set a secret
docker compose --profile s3 up -d s3
docker compose exec s3 sh -c "echo 's3.bucket.create -name tessra' | weed shell"
# then set the Tessra__Storage__* variables in .env (see .env.example) and restart tessra
```

The S3 credentials can also be read from files, e.g. Docker secrets: set `Tessra__Storage__S3__AccessKeyFile` and `Tessra__Storage__S3__SecretKeyFile` instead of the plain values.

To check that storage works, open **Settings › Storage** and click **Test storage**. It writes a small probe object, reads it back and deletes it, and shows which step failed if one does.

To try the whole app on S3 in one step, with the bucket created for you and throwaway credentials:

```bash
docker compose -f deployments/dev/compose.s3.yaml up --build
# open http://localhost:8081; the setup secret is printed by:
docker compose -f deployments/dev/compose.s3.yaml exec tessra cat /data/bootstrap-secret
# when done (removes its data):
docker compose -f deployments/dev/compose.s3.yaml down -v
```

### Running the S3 contract tests

`dotnet test` always runs the storage contract tests (ADR 0006) against local storage. To run them against S3 as well, start the same SeaweedFS that CI uses and point the tests at it. PowerShell:

```powershell
docker run -d --rm --name tessra-test-s3 -p 8333:8333 `
  -v "${PWD}/deployments/ci/seaweedfs-s3.json:/etc/seaweedfs/s3.json:ro" `
  chrislusf/seaweedfs:4.55 server -dir=/data -s3 -s3.port=8333 -s3.config=/etc/seaweedfs/s3.json
$env:TESSRA_TEST_S3_SERVICE_URL = "http://localhost:8333"
$env:TESSRA_TEST_S3_ACCESS_KEY = "tessra-ci"
$env:TESSRA_TEST_S3_SECRET_KEY = "tessra-ci-throwaway-secret"
dotnet test Tessra.slnx --filter StorageContractTests
docker stop tessra-test-s3
```

Any other S3-compatible service works the same way, with `TESSRA_TEST_S3_BUCKET` (default `tessra-test`) naming a bucket the tests may write to. Set `TESSRA_TEST_S3_CONDITIONAL_WRITES=false` for a service that rejects `If-None-Match`.

## License

To be decided (see `PROJECT.md` §17).
