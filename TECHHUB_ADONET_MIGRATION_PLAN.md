# TechHub Direct ADO.NET Migration Report

**Completed:** 2026-12-02  
**Database:** SQLite via `Microsoft.Data.Sqlite` 8.0.11  
**Git:** No commit or push was made; this workspace has no `.git` directory.

## Result

The TechHub business data layer has been converted from EF Core to direct ADO.NET. Active application code no longer defines or references `DbContext`, `DbSet`, `SaveChanges`, `AppDb`, or `Microsoft.EntityFrameworkCore`. `MyForm.csproj` references `Microsoft.Data.Sqlite` directly. The separate administrator ADO.NET demo page, service, tests, and demo guide have been removed because real application workflows now demonstrate ADO.NET.

The existing WinForms structure and navigation remain intact. `MainForm` continues to host the current pages as `UserControl`s. There is no new ORM, database, or parallel business store.

## Implementation map

| Concern | Current direct ADO.NET implementation |
|---|---|
| Connections, schema initialization, versioning, snapshot backup, seed data | [SqliteDatabase.cs](MyForm/Data/SqliteDatabase.cs) |
| Account registration/login, active sessions, role checks, password changes/resets, verification tokens | [AppService.cs](MyForm/Services/AppService.cs) |
| Product/category CRUD, search/filtering, image authorization, inventory | [AppService.cs](MyForm/Services/AppService.cs) |
| Checkout, order headers/items/history/status and stock reserve/restore | [AppService.cs](MyForm/Services/AppService.cs) |
| User/customer management and audit writes | [AppService.cs](MyForm/Services/AppService.cs) |
| Support messages, inbox filtering/read/reply state, settings, dashboard and banners | [AppService.cs](MyForm/Services/AppService.cs) |
| Email delivery audit rows | [EmailNotifications.cs](MyForm/Services/EmailNotifications.cs) |
| Plain persistence entities | [Entities.cs](MyForm/Data/Entities.cs) |
| Isolated integration tests | [SelfTest.cs](MyForm/Validation/SelfTest.cs) |

All data-bearing commands bind values as SQLite parameters. Fixed SQL fragments are selected only from code-defined options. Queries return typed values through `SqliteDataReader`. Multi-step registration, initial administrator/audit writes, profile/address updates, admin mutations, checkout, order status/stock changes, settings/audit changes, message state/replies, and banner/audit changes use `SqliteTransaction`.

The cart remains a transient in-memory UI/session object. Checkout loads current product prices and stock, conditionally decrements inventory, writes order items and address, and commits all changes together. A forced mid-checkout error verifies that order, line, and stock writes roll back.

## Schema and existing data

The default location remains `%LOCALAPPDATA%\TechHub\techhub.db` and the `TECHHUB_DATABASE_PATH` override remains available. The existing table names and column layout are preserved. Schema version 2 initialization uses direct SQLite commands and retains safe defaults, normalized-uniqueness indexes/triggers, and relationship guards. A pre-upgrade SQLite backup is made before upgrading a file whose schema version is older.

No test invokes schema initialization on the user's source database. The migration test copies the existing database using SQLite's backup API into a newly created temporary file, upgrades that copy, and compares users, products, orders, order items, and messages. It also compares the source file hash before and after the exercise. Legacy v1 fixtures verify that duplicated existing records and business values remain intact while new invalid writes are rejected.

## Verification

- Release solution build: **PASS**, zero warnings and zero errors.
- Direct ADO.NET app checks: **PASS**, 211 checks on temporary workflow databases and an isolated snapshot of the existing store.
- Local mail proxy checks: **PASS**, 45 checks.
- Package audit: `MyForm` references `Microsoft.Data.Sqlite 8.0.11`; no EF Core package is listed.
- Active source/dependency scans: no `DbContext`, `DbSet`, `SaveChanges`, `AppDb`, or `EntityFrameworkCore` matches in `MyForm` C# / project / resource files or the Release `.deps.json`.
- No real email was sent. Email paths are exercised as unavailable/cancelled and the app records failure safely.

Exact commands:

```powershell
dotnet build MyForm.sln --configuration Release
dotnet MyForm\bin\Release\net8.0-windows\MyForm.dll --self-test $env:TEMP\TechHub.AdoNetFinalReports
dotnet TechHub.LocalMailProxy\bin\Release\net8.0-windows\TechHub.LocalMailProxy.dll --self-test
dotnet list MyForm\MyForm.csproj package
```

The application check covers schema initialization, parameterized business reads/writes, insert/update/delete behavior, authorization, password hashing and legacy upgrade, verification/reset tokens, dashboard metrics, customer/admin messages, inventory, checkout commit and rollback, cancellation stock restoration, order persistence, banner CRUD, image upload storage, SQL injection resistance, invalid file handling, and migration on a separate copy.

## Manual acceptance still outstanding

The current post-migration Release app was launched with a new temporary database, but the desktop reported its window minimized and the computer-use interface could not interact with it. No screen was manually tested. Automated service checks do not substitute for manually opening the current login, store, cart, checkout, account, order, and admin screens. Real Brevo delivery also remains unverified. Track any interactive checks in [TECHHUB_INTERACTIVE_ACCEPTANCE_REPORT.md](TECHHUB_INTERACTIVE_ACCEPTANCE_REPORT.md).
