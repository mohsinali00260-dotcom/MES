# Manufacturing Execution System (MES)

- `backend/` – .NET 10 modular monolith (Domain, Application, Endpoints, Infrastructure, Api) and tests
- `web/` – React + TypeScript
- `mobile/` – .NET MAUI app (`MES.Mobile`) over a platform-independent client library (`MES.Client`)

## Run

Backend (SQL Server required). Set these as environment variables, never in source control:

    ConnectionStrings__Mes="Server=localhost;Database=Mes;User Id=...;Password=...;TrustServerCertificate=True"
    Jwt__Key="<random, at least 32 bytes>"
    Seed__AdminEmail="admin@example.com"
    Seed__AdminPassword="<at least 10 chars, with a digit and a capital>"

    cd backend && dotnet run --project src/MES.Api --urls https://localhost:5001
    cd backend/tests/MES.Tests && dotnet run               # business-rule tests
    cd backend/tests/MES.IntegrationTests && dotnet run    # HTTP + mobile client library tests

The schema is created on first start. Before production, switch to migrations
(`dotnet ef migrations add Initial -p src/MES.Infrastructure -s src/MES.Api`) on an empty database.

Web: `cd web && npm install && npm run dev` then open http://localhost:5173

Mobile: `dotnet workload install maui` then `dotnet build mobile/MES.Mobile -f net10.0-android -t:Run`.
Enter your server address on the sign-in screen. Phones require a certificate they trust.

## Docker

    cp deploy/.env.example deploy/.env      # fill in every secret
    docker compose -f deploy/docker-compose.yml --env-file deploy/.env up --build

Web: http://localhost:8080. Put a TLS reverse proxy in front before using it on a network:
the bundled setup is plain HTTP and binds to this computer only.

## IIS

`dotnet publish backend/src/MES.Api -c Release -o publish`, install the .NET 10 Hosting Bundle, point a site at
`publish`, and set the settings above as environment variables. Build the web app (`npm run build`) and serve
`web/dist` from the same site or a reverse proxy that forwards `/api` and `/hubs`. Enable WebSockets.

## Machine integration

Set `Ingestion__ApiKey` (at least 32 random characters) on the API, then run the edge gateway near the machines:

    MES_URL=https://mes.example.local MES_API_KEY=... SOURCE=mqtt MQTT_HOST=broker dotnet run --project backend/src/MES.EdgeGateway

`SOURCE` is `mqtt`, `stdin` (one JSON event per line) or `simulate`. Events are written to disk first and resent
until accepted. Payload (SRS section 9):

    {"eventId":"unique-id","machineCode":"MCH-001","status":"Running","temperature":75.5,"speed":120,
     "goodCount":12380,"rejectedCount":120,"eventTimestamp":"2026-12-23T10:30:00Z"}

Counters are cumulative. Open Machine data > Status and choose "Use counter for line output" on exactly one
machine per line, otherwise counters are recorded but not added to production.

## First-time setup order

Units, plant, department, line, machine type, machine, product, shift, users, downtime reasons, then a
production order (Plan, Release, Start).

## Backup

Schedule SQL Server full backups daily and log backups every 15 minutes, copy them off the server, and test a
restore. Example: `BACKUP DATABASE Mes TO DISK = N'/backup/mes.bak' WITH CHECKSUM, COMPRESSION;`
