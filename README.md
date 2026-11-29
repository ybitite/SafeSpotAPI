# SafeSpotAPI - backend and moderation panel for SafeSpot

![.NET](https://img.shields.io/badge/.NET-8-512BD4?style=flat-square)
![EF Core](https://img.shields.io/badge/EF%20Core-9-512BD4?style=flat-square)
[![License](https://img.shields.io/badge/license-Apache%202.0-green?style=flat-square)](LICENSE.txt)

ASP.NET Core API that receives incident reports from the **[SafeSpot Android app](https://github.com/ybitite/SafeSpot)**,
stores them in SQL Server, and lets a moderator validate or reject them from a small web panel.
Only validated reports are returned to the app, which shows them on a map.

> **Résumé en français.** SafeSpotAPI est le serveur de l'application Android SafeSpot (ASP.NET Core 8,
> Entity Framework Core, SQL Server). Il reçoit les signalements (texte, photo, mémo vocal, position,
> date), les garde en attente, et un modérateur les valide ou les rejette depuis le panneau `/admin`
> (protégé par mot de passe). Seuls les signalements validés sont renvoyés à l'application. Projet
> personnel de février à mai 2025, déployé à l'époque sur Azure App Service et Azure SQL.
> Configuration : chaîne de connexion et mot de passe admin par variables d'environnement
> (voir `.env.example`), jamais dans le code.

## Features

- `POST /api/reports`: submit a report (multipart form): description, longitude, latitude, date,
  optional photo and voice memo. Files are stored under `wwwroot/uploads` with random names and a
  whitelist of extensions (10 MB max per file).
- `GET /api/reports`: list the validated reports (used by the app). `GET /api/reports/{id}`: one report.
- **Moderation panel** at `/admin`: pending reports with photo preview and audio player, editable
  description, validation comment, reject; list and deletion of validated reports.
- Moderation endpoints protected by HTTP Basic authentication (`Admin:Username` / `Admin:Password`).
  Without a configured password, moderation is disabled rather than open.
- Swagger UI at `/swagger` in the Development environment.

## Architecture

```
SafeSpotAPI/
├── Program.cs                     DI, static files (/uploads), routes, Swagger (dev)
├── Controllers/
│   ├── ReportsController.cs       public API + moderation endpoints + /admin panel
│   └── AdminController.cs         /Admin/Index, same panel
├── Security/AdminBasicAuthAttribute.cs   Basic auth filter for moderation
├── Data/ReportDbContext.cs        EF Core context: Reports (pending), ValidatedReports
├── Models/                        Report, ReportValidated, AdminViewModel
├── Migrations/                    EF Core migrations (SQL Server)
└── Views/Admin/AdminPanel.cshtml  Razor + Bootstrap moderation page
```

```
 Android app ──POST /api/reports──▶ Reports (pending) ──moderator validates in /admin──▶ ValidatedReports
      ▲                                                                                     │
      └───────────────────────────────GET /api/reports──────────────────────────────────────┘
```

Validation copies the report into `ValidatedReports` (with the moderator's comment and the validation
date) and removes it from `Reports`.

## Getting started

### Requirements

- .NET 8 SDK
- SQL Server: LocalDB (Windows, default), a Docker container, or Azure SQL
- Optional: `dotnet-ef` (`dotnet tool restore`) to manage migrations

### Configuration

Nothing secret is stored in the repository. Settings come from `appsettings.json`, then
[user-secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) or environment variables
(see `.env.example`):

| Setting | Environment variable | Default |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | `ConnectionStrings__DefaultConnection` | SQL Server LocalDB, database `SafeSpotDb` |
| `Admin:Username` | `Admin__Username` | `admin` |
| `Admin:Password` | `Admin__Password` | empty = moderation disabled |

For Azure SQL, prefer Microsoft Entra authentication (`Authentication=Active Directory Default`) so no
password appears in the connection string.

### Run locally

```bash
cd SafeSpotAPI
dotnet user-secrets set "Admin:Password" "a-long-random-password"
dotnet run --launch-profile http   # http://localhost:5266
```

In the Development environment the database and its two tables are created from the current model on
first start. The EF Core migrations in `Migrations/` are older than the model (single table, `Video`
column) and must not be applied as is; regenerate a baseline migration before using
`dotnet ef database update` in production.

Then open http://localhost:5266/admin (user `admin` + your password) or http://localhost:5266/swagger.
The Android emulator reaches this API at `http://10.0.2.2:5266/`, the default URL of the app.

`SafeSpotAPI.http` contains ready-made requests for Visual Studio / Rider / VS Code REST Client.

### Deploy

Any host that runs ASP.NET Core 8 (Azure App Service, a container, a Linux VM behind a reverse proxy).
Set the environment variables above, serve it over **HTTPS only** (Basic auth sends the password in
every request), and keep `wwwroot/uploads` on persistent storage.

## Security notes

- Uploads: random file names, extension whitelist, size limit, `X-Content-Type-Options: nosniff`.
- Moderation endpoints require authentication; public endpoints only create pending reports and read
  validated ones.
- No rate limiting yet: put the API behind a reverse proxy or add ASP.NET Core rate limiting before
  exposing it widely.

## Project status

Personal project (February to May 2025), working with the Android app. A maintenance pass in
November 2026 protected the moderation endpoints, secured uploads, fixed the admin panel route and
hard-coded URLs, removed infrastructure details from the configuration and updated packages.

Next steps worth doing: regenerate a baseline EF migration, move to .NET 10 LTS (.NET 8 support ended
in November 2026), automated tests, rate limiting.

## License

Apache License 2.0, see [LICENSE.txt](LICENSE.txt).

## Author

Youness Bitite - [y.bitite.ch](https://y.bitite.ch)
