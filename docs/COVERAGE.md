# SRS coverage and known gaps (version 1.0 of the code)

## What was verified
| Part | How |
|---|---|
| Domain, Application, Endpoints, client library, edge gateway | Compiled with the .NET 10 SDK |
| Business rules | 21 tests in MES.Tests |
| HTTP API and mobile client library | 82 checks in MES.IntegrationTests (in-memory store, test-only tokens) |
| MQTT to gateway to API | Manual run against a Mosquitto broker: invalid and unknown-machine messages were handled. A valid event was not sent through MQTT |
| Web app | Production build, plus a scripted browser run of the main screens |
| Excel and PDF export | Opened with openpyxl, pdftotext and qpdf |

## NOT built or run yet
The NuGet package feed was not reachable where this was written.
- `MES.Infrastructure` (Entity Framework, SQL Server) and `MES.Api` (JWT, Swagger) have never been compiled.
- `MES.Mobile` (MAUI screens) has never been compiled or run on a device.
- Nothing has run against SQL Server. Docker files and IIS steps are untested.
Expect to fix some compile errors in these three projects on the first build.

## Not implemented or simplified
- Direct OPC UA and PLC drivers. The gateway reads MQTT or JSON lines; put a bridge in front of OPC UA.
- ERP integration (FR-09.11), SMS, Microsoft Teams, Power BI.
- Roles and permissions are fixed in code (`Perm`), not editable tables.
- Users are not restricted to their own plant: everyone with a permission sees all plants.
- People are user accounts; there is no separate Employees table or attendance tracking.
- Finished goods are totals of good output, with no warehouse or shipping.
- Inspection sampling is a sample size and a time frequency; approval is a single step. A failed incoming
  inspection does not automatically block the lot.
- MTBF uses calendar time. Machine utilization depends on the gateway sending events regularly.
- Reports run within the request (limited to one year). PDF export renders Latin characters only.
- No telemetry archival or partitioning; no EF migrations (the schema is created on first start).
- Date and time formats follow the device settings.
- Running several API instances needs a SignalR backplane and a single instance of the periodic jobs.
- Already-open live connections are not cut when a user is deactivated; they receive status and alert IDs only.
- Load, security penetration, backup/restore and user acceptance testing (acceptance criteria 13 and 14) remain.

## Mobile scope
The mobile app covers shop-floor work: dashboard, line monitor, orders, output entry, downtime, inspections and
defects, maintenance requests and work, stock and movements, handover and alerts. Administration (plant setup,
users), report export and audit are web only. Offline queuing applies to output, downtime and material entries;
choosing from lists still needs a connection when the form opens.
