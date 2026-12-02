# Registration validation and administrator checkpoint — 2026-12-02

This checkpoint supersedes earlier registration test counts and the earlier statement that all manual UI testing was blocked. The historical full-project audit follows below. Registration is **PASS** for the executed checks; this is not a claim that every application screen has been manually accepted.

## Root causes and implementation

1. Password validation deliberately raised a general `InvalidOperationException`. The registration screen routed expected input errors through the same modal error handler as other failures, with no field identity or inline message. There was no demonstrated unhandled process crash; a debugger can also pause at a thrown exception that is later caught.
2. Duplicate-email detection correctly normalized and protected emails, but raised the same general exception and followed the same UI path. The protection itself was retained, including database indexes/triggers.

`FieldValidationException` now identifies the invalid registration field. The service owns password policy, email normalization, and duplicate detection; the UI owns confirmation matching, localization, and feedback. A narrowly matched SQLite email-uniqueness violation also becomes the friendly email error. Other unexpected exceptions are safely logged by `AppLog` and displayed as a generic inline registration failure, without exception messages, stack traces, or input values in customer feedback. `AppLog` records operation/type/source/stack and omits exception messages and form data (code inspection).

Passwords still require 8–128 characters, at least one letter and one digit, and no control characters. Passwords are never trimmed; PBKDF2-SHA256 with 210,000 iterations and random salts is unchanged. The service trims outer email whitespace and stores lowercase email. Database lookups use parameterized `lower(trim(Email))` comparison; existing uniqueness constraints are unchanged. No schema changes or account resets were needed.

| Field | Exact English feedback | Exact Arabic feedback |
|---|---|---|
| Password | Password must be 8–128 characters and include at least one letter and one number. | كلمة المرور يجب أن تكون من 8 إلى 128 حرفًا، وتحتوي على حرف واحد ورقم واحد على الأقل. |
| Email | This email is already registered. Please log in or use another email address. | هذا البريد الإلكتروني مسجل بالفعل. يمكنك تسجيل الدخول أو استخدام بريد إلكتروني آخر. |

Validation leaves the screen open and preserves all six entered values. Errors wrap immediately below the relevant input. Submit is disabled, inputs are read-only, and repeat submissions are ignored while processing. Retry clears stale errors. Overlong pasted passwords reach service validation instead of being silently truncated. Successful navigation/feedback occurs after the registration transaction commits; unavailable email verification is reported separately from account creation.

## Executed automated checks

**PASS — Release solution build: 0 warnings, 0 errors. PASS — 247 application checks, including 36 new registration/service/WinForms checks. PASS — 45 local mail-proxy checks.**

| Checks | Result | Evidence type |
|---|---|---|
| Empty, short, >128, digits-only, letters-only passwords rejected without writes | PASS | Executed service calls on temporary SQLite |
| Valid passwords and exact 8/128 boundaries | PASS | Executed PBKDF2 verification and registration |
| Password outer spaces preserved, hashes only, exact-password login after reconnect | PASS | Executed service calls plus SQLite hash read |
| New email, lowercase normalization and trimmed outer spaces | PASS | Executed registration and persisted reads |
| Exact, mixed-case and outer-space duplicate emails | PASS | Executed repeated service registration; one account retained |
| Two simultaneous registrations using the same email | PASS | Executed concurrent requests: one success, one field-specific duplicate error |
| Database uniqueness cannot be bypassed with a direct duplicate write | PASS | Executed direct SQL on the temporary database |
| Password/email inline errors in English and Arabic; preserved fields and retry | PASS | Automated interaction with real WinForms controls via the actual submit handler; separate from manual acceptance |
| Disabled submit/read-only fields and ignored duplicate submission | PASS | Executed WinForms submission checks |
| Language changes retain inputs and relocalize existing errors | PASS | Executed WinForms controls |
| >128-character password retained for correction; confirmation mismatch inline | PASS | Executed WinForms controls |
| Unexpected address-write failure gives generic feedback and no false sign-in | PASS | Injected temporary SQLite trigger failure through actual UI submit handler |
| Failed address write rolls back user and address; corrected registration succeeds | PASS | Executed SQL counts, service retry and login |
| Initial-admin UI success passes exact field/password values and signs in after commit | PASS | Automated WinForms setup submission and independent service login |
| All existing application, migration/snapshot, mail and authorization checks | PASS | Full suites executed |

During test development, a nested `Application.DoEvents` loop cleared the test caller's WinForms synchronization context between submissions. The test harness now restores that context. A read-only source-file hash check also needed shared file access because a database viewer held the real store open. The snapshot test still verifies that the source file is unchanged; initialization/write checks run on a separate copy. These were test-harness fixes, not changes to business persistence.

Reports from the executed run: `%TEMP%\TechHub.RegistrationReports\validation-report.txt`, `%TEMP%\TechHub.RegistrationRun.log`, and `%TEMP%\TechHub.RegistrationBuild.log`. The initial 211 application checks remain included in the final total of 247.

## Executed interactive acceptance

**PASS — Actual Release WinForms customer registration:** opened registration, entered a short password, submitted and observed English inline feedback. Switched to Arabic and dark theme while retaining all inputs and observed the exact Arabic password message. Corrected password/confirmation, submitted an existing mixed-case email, and observed the Arabic inline duplicate-email message. Switched back to English and observed its English translation. Corrected only the email, retried successfully, acknowledged the account-created/mail-unavailable notice, and reached the signed-in storefront. Closed and reopened the application, then logged in with the new account using uppercase email; name, phone and delivery address persisted.

These customer actions used only `%USERPROFILE%\AppData\Local\Temp\TechHub.RegistrationInteractive.20261202\store.db`. No customer registration test wrote to the real database. Boundary-password cases and forced database failures were tested automatically, not all repeated manually. Live verification email delivery was **NOT TESTED** because the isolated store had no sender configuration.

## Requested administrator account

At the owner's explicit request, one NEW administrator was added to the primary store at `%USERPROFILE%\AppData\Local\TechHub\techhub.db`. Before adding it, SQLite backup created `%USERPROFILE%\AppData\Local\TechHub\Backups\before-requested-admin-20261202-142301909.db`. The same insertion/login/authorization procedure succeeded first on a separate temporary snapshot. The transaction inserted one user plus its audit row and compared fingerprints of all pre-existing business records; they remained unchanged. No existing account was reset, promoted, deleted, or edited. The password is generated randomly and stored in SQLite only as PBKDF2; credentials are deliberately omitted from project documentation.

**PASS —** Independent `AppService.Login`, active-session/admin checks, protected settings access and admin overview queries. **PASS —** Actual primary-store WinForms login reached the Arabic admin overview and displayed the new administrator identity and admin navigation. This was a targeted login/permission check; admin CRUD screens were not exercised on the real store.

## Exact changed project files

- `MyForm/Helpers/FieldValidationException.cs` — new typed expected field error.
- `MyForm/Helpers/RegistrationValidationMessages.cs` — new shared localization keys.
- `MyForm/Helpers/Passwords.cs` — typed password feedback; hashing unchanged.
- `MyForm/Services/AppService.cs` — field-specific registration/setup validation and duplicate-email handling.
- `MyForm/UserControls/RegisterControl.cs` — inline localized errors, preserved data, busy/retry handling and post-commit success flow.
- `MyForm/Resources/Strings.resx` — English registration feedback.
- `MyForm/Resources/Strings.ar.resx` — Arabic registration feedback.
- `MyForm/Validation/RegistrationTests.cs` — 36 new isolated service and WinForms regression checks.
- `MyForm/Validation/SelfTest.cs` — run new checks and read source hashes through a shared read-only stream.
- `TECHHUB_FINAL_AUDIT.md` — this checkpoint.
- `TECHHUB_INTERACTIVE_ACCEPTANCE_REPORT.md` — actual interactive results.

The one-off account-provisioning helper was created under `%TEMP%`, not added to the application, and did not introduce a bypass or account-creation command into the shipped code. No Git commit or push was performed; this folder has no `.git` directory.

## Reproduction commands and limits

Run from PowerShell; these commands use absolute paths:

```powershell
Set-Location '%USERPROFILE%\OneDrive\Desktop\Modern'
dotnet build '%USERPROFILE%\OneDrive\Desktop\Modern\MyForm.sln' --configuration Release
dotnet '%USERPROFILE%\OneDrive\Desktop\Modern\MyForm\bin\Release\net8.0-windows\MyForm.dll' --self-test "$env:TEMP\TechHub.RegistrationReports"
dotnet '%USERPROFILE%\OneDrive\Desktop\Modern\TechHub.LocalMailProxy\bin\Release\net8.0-windows\TechHub.LocalMailProxy.dll' --self-test
& '%USERPROFILE%\OneDrive\Desktop\Modern\MyForm\bin\Release\net8.0-windows\MyForm.exe'
```

Close a running Release app before rebuilding its files. Registration is ready for the demonstrated cases. Full customer checkout/admin CRUD acceptance, resizing across all pages and live email delivery remain outside this targeted registration checkpoint. In the isolated store, storefront product cards showed blank image regions; image-path diagnosis was not part of this registration fix. The historical full-project readiness limitation below is not lifted by registration success alone.

---

## Historical full-project audit (before this checkpoint)

# TechHub Final Audit — Direct ADO.NET Migration

**Updated:** 2026-12-02  
**Current result:** All active TechHub business database access is implemented with direct `Microsoft.Data.Sqlite` ADO.NET; no EF Core or `DbContext` dependency remains in active application source or the Release dependency manifest.  
**Git:** No commit or push was performed. This workspace has no `.git` directory, so branch/remote state cannot be verified.

## Executive summary

TechHub was converted from EF Core business persistence to direct ADO.NET while retaining the .NET 8 WinForms and `UserControl` navigation structure. `AppService` now executes parameterized SQL through `SqliteConnection`, `SqliteCommand`, `SqliteDataReader`, and `SqliteTransaction`. Checkout, stock reservation/restoration, user/profile writes, administrative changes, messages, settings, banners, and audit records use SQLite transactions where several writes must stay consistent.

The separate ADO.NET lesson page and its implementation were removed after moving CRUD coverage to the real TechHub business tables. The database schema version, table names, existing data path, authentication hash scheme, and legacy record behavior were preserved. Before migration tests, the current database is copied to a separate disposable file; schema-upgrade tests operate on the copy. The source database file is verified unchanged.

Release builds successfully with zero warnings and errors. The ADO.NET application self-test passed 211 checks on temporary or copied databases, and the local mail proxy passed 45 checks. The Release app was started on a new temporary database for a UI smoke check, but the window opened minimized and the computer-use interface could not interact with it; signed-in WinForms workflows remain untested manually. See [TECHHUB_INTERACTIVE_ACCEPTANCE_REPORT.md](TECHHUB_INTERACTIVE_ACCEPTANCE_REPORT.md).

## Architecture and database

- Desktop project: .NET 8 Windows Forms, `MainForm` is the only `Form`, and existing pages remain `UserControl`s.
- Database: SQLite using the `Microsoft.Data.Sqlite` NuGet package (8.0.11). The active application package list contains `Microsoft.Data.Sqlite` only; no EF Core package is referenced.
- Default database: `%LOCALAPPDATA%\TechHub\techhub.db`; tests can select a file with `TECHHUB_DATABASE_PATH`.
- Schema/connection layer: [SqliteDatabase.cs](MyForm/Data/SqliteDatabase.cs) opens connections with foreign keys enabled, creates snapshots, initializes version 2 schema, applies safe column/index/trigger upgrades, and seeds defaults.
- Business services: [AppService.cs](MyForm/Services/AppService.cs) implements account/session security, products, categories, profiles, checkout, inventory, orders, users/roles, messages, settings, dashboard metrics, banners, image authorization, and audit entries.
- Email delivery records use direct parameterized ADO.NET in [EmailNotifications.cs](MyForm/Services/EmailNotifications.cs). Network delivery stays outside database transactions.
- Data entities are simple C# records/classes in [Entities.cs](MyForm/Data/Entities.cs); no ORM context or change tracking remains.

Persisted business tables remain `Users`, `Roles`, `Addresses`, `Categories`, `Products`, `Orders`, `OrderItems`, `Settings`, `Messages`, `SecurityTokens`, `EmailDeliveries`, `Audit`, and `Banners`, plus `TechHubSchema`. Existing databases are not replaced. Prior schemas are backed up before version 2 upgrades; tests verify a separate copy before applying upgrades.

## ADO.NET compliance assessment

**PASS — code inspection and execution.** Business queries and writes use fixed SQL text with bound parameters. Data reads are mapped with `SqliteDataReader`. Multi-step registration, initial admin/audit creation, profile/address updates, user administration, checkout/order lines/stock/address, order status and stock restoration, settings/audit, message status/reply state, and banner/audit operations use `SqliteTransaction`.

Automated checks exercised parameterized CRUD and search, SQL-injection-shaped input, transaction commit and rollback, stock restoration, authorization, password hashing and legacy-hash upgrade, reset/verification-token consumption, persistence across reopened connections, schema initialization, foreign-key checks, invalid database/error handling, and version-one migration on a disposable copy. Detailed checks are emitted by `--self-test`.

The cart remains the existing in-memory customer-session object; checkout persists the cart's products, quantities, order details, address, and stock changes atomically. This retains the existing storefront behavior. It is not a persisted cart feature.

## Build and automated test results

| Check | Result |
|---|---|
| `dotnet build MyForm.sln --configuration Release` | **PASS** — 0 warnings, 0 errors |
| App self-test on `MyForm.dll --self-test <temp report dir>` | **PASS** — 211 checks; disposable workflow DB and separate copy of the existing database |
| Local mail proxy `TechHub.LocalMailProxy.dll --self-test` | **PASS** — 45 checks |
| `dotnet list MyForm\MyForm.csproj package` | **PASS** — only `Microsoft.Data.Sqlite 8.0.11` as an app-level database package |
| Active application source scan for `EntityFrameworkCore`, `DbContext`, `DbSet`, `SaveChanges`, `AppDb` | **PASS** — no matches |
| Release `.deps.json` scan for `EntityFrameworkCore` | **PASS** — no matches |

Commands:

```powershell
dotnet build MyForm.sln --configuration Release
dotnet MyForm\bin\Release\net8.0-windows\MyForm.dll --self-test $env:TEMP\TechHub.AdoNetFinalReports
dotnet TechHub.LocalMailProxy\bin\Release\net8.0-windows\TechHub.LocalMailProxy.dll --self-test
```

The self-test redirects its write workflows to newly created temporary SQLite files. It uses SQLite backup to copy the normal database to a temporary path before exercising initialization; it compares record counts and file hashes to verify that the source database did not change.

## Security and data safety

- All application data values in business queries are SQL parameters; dynamic clauses are selected from fixed, code-defined fragments.
- Passwords continue to use PBKDF2-SHA256 hashes with random salts; recognized legacy SHA-256 hashes are upgraded on successful login. Password hashes are not returned by login results or admin user listings.
- Persisted active-account, role, and password-hash checks are re-read for each protected service operation. Customer sessions cannot access admin operations.
- Email verification/reset codes are hashed, expire, are single-use, and have request throttling.
- SQLite foreign keys are enabled for every opened connection. Schema indexes/triggers preserve normalized uniqueness and legacy relationship constraints.
- No credentials were added to source or documentation. Email delivery tests use cancellation/mocks and do not send live messages.
- The user's original SQLite database was not passed to schema initialization during tests and remained byte-for-byte unchanged in the snapshot verification.
- The canonical `MyForm\bin\Release\net8.0-windows` output is rebuilt without EF Core. Historical `Backups` and the separate `MyForm\bin\Phase3Release\net8.0-windows` output still contain pre-migration EF files; they are not referenced by the solution or the current Release output and should not be used as the deliverable build.

## Manual UI acceptance and remaining limitations

The post-migration Release app was started against a new temporary database at `%USERPROFILE%\AppData\Local\Temp\TechHub.AdoNetUi.28117dea86aa49938f8ef7fbf3e8ff2e\store.db`. The desktop reported the app window minimized; the computer-use interface could not retrieve a usable window state, so no page was visually or manually tested. Automated service checks passed, but manual observation does not yet confirm that the current login, setup, shop, cart, checkout, orders, profile, admin dashboard, catalog, users, settings, inbox, or reports screens behave correctly with the new implementation. Email delivery through an actual Brevo account was not tested.

Before a live CS312 demonstration, launch the newly built Release app with a disposable store database, exercise customer browsing/cart/checkout/order history and administrator catalog/order/settings/inbox workflows, verify persistence after restart, then update the interactive report with the screens actually observed.
