# Tessra

> Your files. Your infrastructure. Your workflows.

Tessra is an open-source, self-hosted file hosting, sharing and automation platform. ShareX is its first-class client. **Status: 0.0 architecture spike. Not for real use yet.** See [`PROJECT.md`](PROJECT.md) for the specification and [`docs/spike-0.0.md`](docs/spike-0.0.md) for what the spike proved.

## Layout

```text
backend/Tessra.Api     ASP.NET Core (.NET 10) API, storage, auth, share pages
backend/Tessra.Tests   xUnit integration tests (real SQLite + local storage)
frontend/              Nuxt 4 SPA dashboard (Nuxt UI)
deployments/           ShareX template, dev S3 config
docs/adr/              Architecture decision records
```

## Run it (Docker)

```bash
cp .env.example .env
# Fill in Tessra__Spike__UploadToken and Tessra__Spike__AdminPassword:
#   openssl rand -base64 32
docker compose up --build
```

Open http://localhost:8080 and sign in with the admin password.

### ShareX

1. Open `deployments/sharex/tessra-spike.sxcu` and replace `REPLACE_WITH_TOKEN` with your upload token. Change `RequestURL` if Tessra isn't at `localhost:8080`. With Docker in WSL2, `localhost` works from Windows.
2. Double-click the file to import it into ShareX. Under Destinations, set the image, text and file uploaders to the custom ones and select "Tessra (spike)" in Custom uploader settings. Make sure After capture tasks includes "Upload image to host".
3. Capture something. The clipboard gets the raw link. ShareX's history keeps the deletion link, which opens a confirmation page.

Treat the edited `.sxcu` as a secret: it contains your token.

Upload with curl:

```bash
curl -H "Authorization: Bearer $TOKEN" -F "file=@screenshot.png" http://localhost:8080/api/v1/uploads
```

## Develop

Requirements: .NET SDK 10.0.4xx, Node 24, pnpm 11.

```bash
# API on :5080 (Development environment)
cd backend/Tessra.Api
export Tessra__Spike__UploadToken=$(openssl rand -base64 32) Tessra__Spike__AdminPassword=dev-password-123
dotnet run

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

## License

To be decided (see `PROJECT.md` §17).
