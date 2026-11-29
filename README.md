# SafeSpotAPI - backend and moderation panel for SafeSpot

![.NET](https://img.shields.io/badge/.NET-10%20LTS-512BD4?style=flat-square)
![EF Core](https://img.shields.io/badge/EF%20Core-10-512BD4?style=flat-square)
![Tests](https://img.shields.io/badge/tests-77%20passing-2ea44f?style=flat-square)
[![License](https://img.shields.io/badge/license-Apache%202.0-green?style=flat-square)](LICENSE.txt)

ASP.NET Core API that receives incident reports from the **[SafeSpot Android app](https://github.com/ybitite/SafeSpot)**,
keeps them pending until a moderator validates them in a web panel, then serves the validated reports
to the app's map.

> **Résumé en français.** SafeSpotAPI est le serveur de l'application Android SafeSpot (.NET 10, EF Core,
> SQL Server, SQLite en local). Il reçoit les signalements (texte ou mémo vocal, photo, position, date),
> les garde en attente, et des modérateurs les valident, corrigent ou rejettent dans le panneau `/admin`
> (comptes avec rôles Modérateur et Administrateur, journal de modération). Seuls les signalements validés
> sont renvoyés à l'application. Sécurité : aucun secret dans le code, cookies sécurisés, jetons
> antiforgery, limitation de débit, en-têtes de sécurité, contrôle du contenu des fichiers envoyés.
> En production, Azure SQL fonctionne en authentification Microsoft Entra seulement. Lancement local en
> une commande : `dotnet run` (SQLite et données de démo) ou `docker compose up --build`. 77 tests xUnit.

## Screenshots

| Sign in | Moderation | Journal |
|---|---|---|
| ![Sign in](docs/screenshots/login.png) | ![Moderation panel](docs/screenshots/panel.png) | ![Journal](docs/screenshots/journal.png) |

## Features

**Public API (used by the app)**
- `GET /api/reports?page=1&pageSize=100`: validated reports, newest first. The body is a JSON array
  (unchanged since 2025); paging is in the `X-Total-Count`, `X-Page`, `X-Page-Size` headers.
- `GET /api/reports/{id}`: one validated report.
- `POST /api/reports` (multipart): description and/or voice memo, longitude, latitude, `date_Time`,
  optional photo. Answers `201` with the pending id, or `400` with RFC 7807 validation details.
- `GET /uploads/{file}`: photos and voice memos of validated reports (pending files are visible to
  moderators only). Range requests are supported for audio seeking.
- `GET /health`: liveness plus database check.

**Moderation panel (`/admin`)**
- Pending reports, oldest first: photo zoom, audio player, map link; validate with a public comment and
  an optionally corrected description, or reject with a reason (the report and its files are deleted).
- Validated reports: search, edit the public text, remove from the map.
- Moderation journal: who validated, rejected, edited or deleted what, and account changes.
- Accounts with two roles: *Moderator* (reports) and *Admin* (reports + accounts). Disabling an account,
  changing its role or resetting its password signs it out immediately.

## Architecture

```
SafeSpotAPI/
├── Program.cs                      composition: database, auth, rate limiting, headers, errors, health
├── Controllers/
│   ├── ReportsController.cs        public API (list, get, submit)
│   ├── UploadsController.cs        /uploads/{file} with access check
│   ├── AdminController.cs          panel: reports, validate/reject/edit/delete, journal
│   ├── AccountController.cs        sign-in, sign-out, password change
│   └── ModeratorsController.cs     account management (Admin role)
├── Services/
│   ├── ReportService.cs            report life cycle + moderation journal
│   ├── ModeratorService.cs         accounts, PBKDF2 hashes, lockout
│   ├── FileSignatureValidator.cs   extension + magic-number checks
│   └── FileStorage.cs              uploads folder outside wwwroot
├── Security/                       security headers middleware, cookie validation, policies
├── Data/                           DbContext, startup initializer, demo data
├── Migrations/                     Baseline (2025 schema) + ModerationAccountsAndAudit
├── Contracts/ Models/ Options/     request/response DTOs, entities, typed settings
└── Views/ wwwroot/                 Razor panel (Bootstrap with SRI, no inline script)
SafeSpotAPI.Tests/                  xUnit: unit tests + integration tests (WebApplicationFactory)
```

```
 Android app ──POST /api/reports──▶ Reports (pending) ──moderator validates in /admin──▶ ValidatedReports
      ▲                                                                                     │
      └──────────────────── GET /api/reports  +  GET /uploads/{file} ───────────────────────┘
```

## Run locally

**One command, no database to install** (SQLite file and demo reports, Development environment):

```bash
cd SafeSpotAPI
dotnet run            # http://localhost:5266/admin  and  http://localhost:5266/swagger
```

On first start a development administrator is created and its random password is printed once in the
console (`Development administrator created: user 'admin', password '...'`). To choose it yourself, run
`dotnet user-secrets set "Admin:Password" "a-long-password"` before the first start.

**With Docker** (same settings, data kept in a volume):

```bash
echo "SAFESPOT_ADMIN_PASSWORD=choose-a-long-password" > .env
docker compose up --build   # http://localhost:5266/admin
```

The Android emulator reaches the API at `http://10.0.2.2:5266/`, the app's default URL.

**Tests**

```bash
dotnet test                 # 77 tests: unit + integration, in-memory SQLite, no external service
```

## Configuration

Nothing secret is stored in the repository. Settings come from `appsettings.json`, then user-secrets
(development) or environment variables (`Section__Key`, see `.env.example`).

| Setting | Default | Notes |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | LocalDB (SQLite file in Development) | Azure SQL: see below |
| `Database:Provider` | `SqlServer` (`Sqlite` in Development) | |
| `Database:MigrateOnStartup` | `false` | apply EF migrations at startup |
| `Database:SeedDemoData` | `false` (`true` in Development) | only on an empty database |
| `Admin:Username` / `Admin:Password` | `admin` / empty | first administrator, only while no account exists |
| `Storage:UploadsPath` | `App_Data/uploads` | outside `wwwroot`; mount persistent storage |
| `Storage:MaxFileBytes` | 10 MB | per file |
| `RateLimiting:*` | 10 submissions / 15 min, 10 sign-ins / 5 min, 300 requests / min per IP | |
| `ReverseProxy:Enabled` | `false` | trust `X-Forwarded-For` behind App Service or a proxy |
| `DataProtection:KeysPath` | `App_Data/keys` | keeps sign-in cookies valid across restarts |

### Azure SQL: Microsoft Entra authentication only

The production database runs with **Microsoft Entra-only authentication** (SQL logins disabled). Keep it
that way: the App Service uses its managed identity, declared as a database user, and the connection
string carries no password:

```
Server=tcp:<server>.database.windows.net,1433;Database=SafeSpotDb;Authentication=Active Directory Default;Encrypt=True
```

Grant the identity only what the app needs (`db_datareader`, `db_datawriter`, plus `db_ddladmin` only
while running migrations).

### Database migrations

`Migrations/` holds a **Baseline** migration matching the schema deployed in 2025 and
**ModerationAccountsAndAudit** (accounts, journal, indexes, `CreatedAt`, `ValidatedBy`). The 2025
migrations described an older schema and are kept for history in `Migrations/Legacy` (not compiled).

For the existing 2025 database, mark the baseline as applied once, then migrate:

```sql
INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('20261129230749_Baseline', '10.0.15');
```

```bash
dotnet ef migrations script --idempotent -o migrate.sql   # review, then run it as an Entra admin
```

Uploads of 2025 were stored in `wwwroot/uploads`: copy them to `Storage:UploadsPath` (file names are kept).

## Security

- No secret in code; configuration through user-secrets and environment variables.
- Panel: cookie authentication (HttpOnly, SameSite=Strict, Secure), revalidated on each request,
  PBKDF2 password hashes, 12-character minimum, lockout after 5 failures, antiforgery tokens on every
  form, no open redirect.
- Rate limiting per IP on submissions, sign-in and globally (`429` + `Retry-After`).
- Headers: strict Content-Security-Policy (no inline code), `X-Frame-Options: DENY`, `nosniff`,
  `Referrer-Policy`, `Permissions-Policy`, HSTS; uploads served with a sandbox CSP.
- Uploads: extension whitelist per kind, magic-number check, size limit, random names, stored outside
  `wwwroot`, pending files hidden from the public.
- Server culture forced to invariant, so coordinates sent as `46.94809` are read correctly whatever the
  server language.
- Logs: HTTP method, path, status and duration only (no bodies, no query strings); moderation journal in
  the database.

## CI

`docs/ci/dotnet.yml` builds with warnings as errors, runs the tests, checks that the migrations match
the model and builds the Docker image. Move it to `.github/workflows/` to enable it (the token used for
this pull request cannot push workflow files).

## License

Apache License 2.0, see [LICENSE.txt](LICENSE.txt).

## Author

Youness Bitite - [y.bitite.ch](https://y.bitite.ch)
