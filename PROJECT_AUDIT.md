# TechHub project audit

Audit date: 2026-11-26

> Historical baseline report. The December 2, 2026 migration supersedes the EF Core findings below: active TechHub source now uses direct `Microsoft.Data.Sqlite` ADO.NET and `SqliteDatabase` initialization. See [TECHHUB_FINAL_AUDIT.md](TECHHUB_FINAL_AUDIT.md) for current implementation, test counts, and limitations.

This audit was completed before source changes. The solution is a small, local desktop storefront rather than a client/server application. The baseline Release build completed with zero warnings and zero errors, and the existing app self-test completed 63 checks. Those checks are useful regression coverage, but they did not prove that the Windows Forms UI was exercised interactively and they did not cover service-layer authorization.

## Architecture overview

- `MyForm.sln` contains the `MyForm` WinForms application, `TechHub.LocalMailProxy`, and `TechHub.LocalMailProxy.Security`.
- The application targets `net8.0-windows` with WinForms and nullable reference types enabled. `MainForm` is the only `Form`; the rest of the application screens are `UserControl` classes hosted in a shared `pageHost`.
- Navigation is implemented by `MainForm` through `Show*` methods and a dynamically rebuilt sidebar. Customer and administrator screens are selected from the in-memory `CurrentUser`.
- Persistence is EF Core 8 over SQLite. `AppDb` resolves the database to `%LOCALAPPDATA%\TechHub\techhub.db`, unless `TECHHUB_DATABASE_PATH` is set. Startup calls `EnsureCreated`, then applies a hand-written safe migration routine.
- `AppService` contains authentication, account management, catalog, checkout, order, message, banner, settings, and image operations. There is no separate repository layer.
- Passwords use PBKDF2-SHA256 with a per-password random salt. Legacy SHA-256 values are upgraded after a successful login. Reset and verification tokens are stored as SHA-256 hashes.
- Email is sent through a separate loopback-only ASP.NET Core service. Its Brevo API key and local bearer token are encrypted with Windows DPAPI.
- NuGet dependency: `Microsoft.EntityFrameworkCore.Sqlite` 8.0.11. The proxy uses the .NET 8 shared ASP.NET Core framework and the security project reference.

## Forms and controls inspected

`LoginControl`, `RegisterControl`, `PasswordResetControl`, `EmailVerificationControl`, `ShopControl`, `OrdersControl`, `ContactControl`, `AccountControl`, `AdminOverviewControl`, `AdminCatalogControl`, `BannersControl`, `UsersControl`, `MessagesControl`, and `SettingsControl` were inspected, along with `MainForm`, the data model, startup, service, mail proxy, image storage, password helper, and self-tests.

## Critical issues

1. **Service-layer authorization is incomplete.** Administrator operations accept an `actorId` but do not verify that the actor is an active administrator. Catalog, banner, settings, user-management, order-status, support-reply, and audit-producing methods can therefore be called by a non-admin caller in the same process. `IsAdmin` trusts the supplied `User.RoleId` and does not verify the persisted account is active.
2. **Startup can fail twice.** `MainForm` catches an `AppDb.Initialize` exception, but immediately calls `Service.NeedsSetup`, which opens the same unavailable database and can throw before the startup error message is shown. The application needs a deterministic database-error screen/state.
3. **Account registration is not atomic.** The user is saved before the optional address is saved. A second-save failure leaves a partially registered account. Initial-admin creation similarly saves the account and audit record in separate commits.
4. **SQLite schema constraints are weaker than the model.** Hand-written legacy table creation has no foreign keys, no unique case-insensitive email constraint, and several nullable/type differences from the EF model (`OrderItem.ProductId`, `Orders.UserId`, `Audit.TargetId`, and decimal values). Existing records are preserved, but invalid relationships can be inserted by direct database writes.

## High-priority issues

- Email uniqueness is checked in application code with `ToLower()` but the EF unique index is normally binary/case-sensitive. Concurrent or case-variant registrations can still produce integrity errors or duplicate logical addresses.
- `CreateInitialAdmin` and several writes have no transaction around all related changes. A failure after the primary write can leave incomplete audit/address data.
- `Checkout` creates order numbers from second-resolution time plus a two-digit random suffix. Collisions are unlikely but possible, and the database has no unique order-number index.
- `Products`, `Users`, messages, and order searches build `Contains` queries without explicit limits on input length. The UI is local, but long search values can create unnecessary work and error-prone input.
- Password validation accepts six-character passwords and does not reject control characters or impose a maximum length. This is weak for an administrator account and permits excessive PBKDF2 work from unbounded input.
- `SaveProduct` validates negative price/stock but does not verify that the category exists or that names/descriptions stay within reasonable bounds.
- The initial data-access error is shown with raw exception text, which may disclose filesystem/SQLite details to an end user.
- Email delivery records are written after the business operation and delivery failures are intentionally non-transactional; this is acceptable behavior but needs clear operational reporting.

## Medium-priority issues

- Several UI operations do synchronous database work on the UI thread, including catalog refreshes, dashboard metrics, message details, and search-on-every-keystroke. A large database can make the window appear frozen.
- `UsersControl` performs a role query per row (`RoleName`), creating an N+1 query pattern.
- Administrator navigation includes both “My orders” and “Orders desk”, which open the same screen.
- `AdminCatalogControl` presents “Create or rename category” while saving the currently selected category; the distinction between create and rename is not obvious.
- Product and banner image references are user-selected file paths copied into the data directory, but old uploaded files are not cleaned up when records are replaced/deleted.
- UI controls do not consistently set maximum text lengths, accessible names, or resize behavior. Fixed widths are used in most forms; smaller DPI/scaling configurations need manual review.
- Async event handlers are `async void` by WinForms necessity. Most catch exceptions, but the pattern does not prevent double-click/re-entrant submissions.
- Message filtering and selection perform a second full inbox query for every selection.

## Security findings

- Positive findings: PBKDF2 hashes use random salts; legacy hashes are upgraded; reset/verification codes are random, expiring, single-use, and stored hashed; login rejects inactive users; the mail proxy binds to loopback, requires a bearer token, validates origin, limits body/rate, and uses an idempotency ledger; no API key marker is embedded in source.
- Negative finding: UI visibility is currently the main administrator boundary. Business/service methods must independently verify active administrator identity.
- Email and phone normalization is implemented, but the database does not enforce normalized uniqueness.
- Password reset intentionally avoids revealing whether an address exists. Error dialogs elsewhere should continue to avoid sensitive data.
- No hardcoded administrator password was found. The first administrator is created through setup and the mail proxy configuration is external/DPAPI-protected.

## Database investigation

The engine is SQLite through `Microsoft.EntityFrameworkCore.Sqlite` 8.0.11. The database path is `%LOCALAPPDATA%\TechHub\techhub.db`, overrideable with `TECHHUB_DATABASE_PATH`. The mapped tables are `Users`, `Roles`, `Addresses`, `Categories`, `Products`, `Orders`, `OrderItems`, `Settings`, `Messages`, `SecurityTokens`, `EmailDeliveries`, `Audit`, and `Banners`, plus the migration marker `TechHubSchema`.

Startup creates a pre-v1 backup beside an existing database before the hand-written migration. The migration is additive and transactional, and the existing self-test verifies legacy records and backup contents. No pre-existing production database was present in the workspace sandbox for direct inspection; the self-test used isolated temporary databases. A real deployment database should still be inspected with SQLite read-only tooling before applying any future migration.

The application does not expose password hashes or credentials in reports. Administrator presence is determined by an active user whose role name is `Admin`; there is no default password. If no active administrator exists, setup allows creation of the first administrator while preserving customer records.

## UI/UX findings

The project already has a coherent navy/blue theme, shared typography helpers, consistent cards/buttons, and professional grid header styling. Obvious remaining issues are fixed-width form layouts, duplicate administrator order navigation, search-triggered synchronous refreshes, limited loading/empty-state feedback, and no protection against repeated submit clicks.

## Recommended fixes

1. Add a single service-layer active-user/admin authorization guard and apply it to every admin read/write and actor-based operation.
2. Make startup retain the initialization exception and render a safe database-unavailable state without issuing another database query.
3. Use transactions for registration/address and initial-admin/audit writes.
4. Add safe additive database checks for normalized email uniqueness, core foreign-key/index integrity where existing data permits, and a unique order-number index. Back up before applying these changes and report conflicts without deleting records.
5. Strengthen password and text validation, validate category existence, and bound search inputs.
6. Add regression tests for unauthorized service calls, startup failure handling, duplicate case-insensitive email, and atomic registration.
7. Improve UI responsiveness and submit-state handling after security/data fixes, then perform manual DPI/resizing and navigation checks.
