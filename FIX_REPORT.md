# TechHub second-pass verification report

Date: 2026-11-26

> Historical verification report. It predates the direct ADO.NET migration completed on 2026-12-02. Its schema/context descriptions are historical; see [TECHHUB_FINAL_AUDIT.md](TECHHUB_FINAL_AUDIT.md) for current status.

## Readiness assessment

**Core application code is ready for a controlled deployment-database review and manual UI acceptance pass. It is not yet verified for production use.** Debug and Release builds pass for the WinForms app, mail proxy, and shared security project. The app regression suite passes 123 checks and the mail proxy suite passes 45. The checked database paths resolved inside the application sandbox; no deployment database was available, and no production records were inspected or changed. UI interactions beyond source inspection could not be completed because the release app did not produce a targetable desktop window in this session.

## Verified fixes

- **Admin authorization is enforced in `AppService`.** Privileged methods now receive an authenticated `User` session object instead of trusting a caller-supplied numeric actor ID. `AppService` keeps session state privately and checks that the exact object came from login/registration/bootstrap, that its database row is still active, and that its persisted password hash still matches the session. Administrator actions also re-read the persisted role. Forged copies, role edits on a copied object, demoted admins, deactivated users, password-reset stale sessions, and logged-out sessions are rejected. Password hashes are removed from user objects returned by authentication and user-list/account-management methods.
- **The authorization regression tests call the service directly.** They reject customer calls to settings, user lists/roles, catalog writes/deletes and archive reads, account creation/promotion/reset/deactivation, inbox, banners, image storage, metrics, verification for another account, order confirmation/status changes, and administrator replies. Customer settings reads omit administrator/sender email details.
- **Administrator bootstrap and last-admin protections are exercised in isolated SQLite databases.** The first administrator is created without a source default password; a simulated audit insert failure rolls back the account. Repeated setup is rejected. Role changes and activation/deactivation preserve an active administrator, and self-demotion/self-deactivation are rejected.
- **Bootstrap handles duplicate legacy role rows.** Setup detection considers every persisted role named Admin, and an isolated duplicate-role fixture verifies that an active administrator on a second matching role still blocks bootstrap.
- **Database initialization is versioned and backed up before schema creation/upgrade.** The v1-to-v2 migration takes a SQLite online backup before `EnsureCreated`, retains old records, and adds normalized unique indexes when existing values allow them. Where pre-existing duplicate normalized values exist, it keeps every row, logs a generic diagnostic, withholds the conflicting unique index, and installs triggers to reject new duplicate writes. Legacy relationship triggers and new-database foreign keys reject invalid relationships on new writes. New order IDs use GUID-derived suffixes and a unique normalized order-number index/trigger protects collisions.
- **Data changes are safer.** Registration/address and initial-admin/audit writes are transactional. Admin settings, account, status, role, banner, category, and product writes use transactions where related audit or inventory changes are made. Product, stock, category, order, and common relationship validation is tested. Passwords enforce 8–128 characters, letter plus digit, and no control characters. Login work is bounded and PBKDF2/legacy hashes remain supported; returned user objects and user lists do not expose password hashes.
- **Startup failure handling avoids a second database query after initialization failure.** Tests cover a missing database, an unopenable database path, and corrupt SQLite contents. The main window takes the safe startup error state for the latter two, while a missing database opens into first-admin setup.
- **Input and UI safeguards improved.** Service methods bound search and common field lengths; UI text boxes now mirror field/password/search limits. Password confirmation was added for account edits and admin-managed initial/reset passwords. Major save/send/checkout/delete actions disable their button and show a wait cursor while running. Replacing a page disposes the prior controls. The duplicate “My orders” admin nav item was removed and catalog category creation has an explicit “New category” action.

## Baseline issue disposition

| Baseline issue from `PROJECT_AUDIT.md` | Disposition and evidence |
| --- | --- |
| Critical: admin service methods trusted actor IDs/UI visibility; stale or forged users could pass | **Fixed and tested.** Session-bound `User` objects plus persisted active/password/role checks cover each privileged method. Direct unauthorized-call, forged-copy, demotion, deactivation, password-change, and logout tests pass. See `MyForm/Services/AppService.cs`, `MyForm/MainForm.cs`, `MyForm/Validation/SelfTest.cs`. |
| Critical: startup could query the failed database again | **Fixed and tested.** Initialization failure now selects the safe error screen before setup/login queries. Missing, corrupt, and unopenable path tests pass. Interactive presentation of the error screen could not be verified. See `MyForm/MainForm.cs`, `MyForm/Validation/SelfTest.cs`. |
| Critical: user/address and initial-admin/audit writes were non-atomic | **Fixed and tested.** Transactions wrap registration/address and initial-admin/audit. A database trigger injects an audit failure and the test verifies both writes roll back. See `MyForm/Services/AppService.cs`, `MyForm/Validation/SelfTest.cs`. |
| Critical: legacy SQLite tables lacked constraints and differed from EF models | **Partially fixed.** New databases use EF foreign keys. Legacy v1 databases receive safe relationship and value/uniqueness triggers and indexes without table rebuilds. A fixture checks rejected writes and preservation of records, including duplicates. Existing bad relationships/values are preserved and not scrubbed; actual production integrity remains unknown. See `MyForm/Data/AppDb.cs`, `MyForm/Validation/SelfTest.cs`. |
| High: logical email uniqueness and concurrent/case-variant duplicate risk | **Fixed for new writes, existing conflicts preserved.** Normalization, normalized unique index, trigger, and case-variant tests pass. A deployment database that already contains duplicates will retain them and not get the unique index until conflicts are resolved. |
| High: order number collision risk/no unique index | **Fixed for new writes.** GUID suffix plus normalized unique index/trigger. Migration test verifies duplicate legacy order numbers remain intact and new duplicates fail. |
| High: search input not length bounded | **Fixed.** Service limit is 120 characters and UI search boxes use the same limit; service test covers excess input. |
| High: weak/unbounded password validation | **Fixed.** Service hashing validates 8–128 characters, letter/digit, no controls; verification/login work is capped. Tests cover limits. |
| High: product category/name/description/price/stock validation | **Fixed.** Service verifies category and bounds name/description and amounts; SQLite triggers reject negative price/stock on new writes. Tests cover service and migration database paths. |
| High: startup error exposed raw technical exception | **Fixed by source review.** UI displays a safe message and exception type; details go to local diagnostics. Startup failure test confirms state, but visual message still needs manual verification. |
| High: email delivery logging is non-transactional | **Partially addressed / remains by design.** Delivery remains independent of business writes and records are best-effort; failures are surfaced to callers. This is documented behavior, not an atomic guarantee. Logs avoid mail content and credentials. |
| Medium: synchronous database work/search-on-every-keystroke can freeze large-data UI | **Not fixed.** Service calls in many controls are synchronous; no large-database responsiveness test was run. Debounce/async data-loading can be evaluated after measuring real data volume. |
| Medium: user list made role query per row | **Fixed.** Roles are fetched once and mapped locally. Source inspection; users workflow runs in app tests. |
| Medium: duplicate admin “My orders”/“Orders desk” navigation | **Fixed.** Admin sees only the order desk. Source inspection; interactive nav still needs manual verification. |
| Medium: category create/edit action ambiguous | **Improved.** Added an explicit “New category” action. Interactive workflow needs manual verification. |
| Medium: replaced/deleted images left on disk | **Not fixed.** Existing image cleanup behavior remains to avoid deleting files that may be shared or referenced by old records. |
| Medium: fixed widths, accessibility and resizing/DPI coverage incomplete | **Partially fixed / manual verification required.** Search and field limits improved; DPI autoscaling and minimum size exist. Fixed-width panels remain and no real interactive resizing/DPI session was possible. |
| Medium: async double-submit/reentrancy | **Partially fixed.** Busy-state disabling covers major async submit and destructive/save actions. Quick synchronous actions and search refreshes are not globally serialized. Source inspection; UI behavior not interactively exercised. |
| Medium: inbox selection queried the inbox again | **Not fixed.** Detail selection still performs a follow-up query. This remains a performance issue. |
| Security positive controls (PBKDF2, reset tokens, inactive login, DPAPI loopback mail proxy) | **Verified by source and automated tests.** Password/token/proxy tests pass; live Brevo delivery is not tested and requires user configuration. |
| Admin account existence in deployment DB | **Unverified.** No real deployment database was available. Isolated bootstrap and login are tested; no credentials were created in a real database. |

## Build and test results

- **Debug:** `MyForm.csproj` and `TechHub.LocalMailProxy.csproj` build successfully with zero warnings/errors; the referenced `TechHub.LocalMailProxy.Security` project builds in both. `dotnet build MyForm.sln` itself exits 1 in this host without a diagnostic (the diagnostic log points to missing .NET workload resolver SDK locator directories). Component builds compile all three solution projects successfully.
- **Release:** `build.ps1` restores and builds proxy and app, bundles the proxy beside the app, and finishes with zero warnings/errors.
- **App tests:** 123 checks pass in Debug and Release. The suites cover login, bootstrap, permission denials, session revocation, workflow CRUD, input limits, startup failures, rollback, v1 backup, schema upgrade, duplicate preservation and database guards. Tests use temporary databases for mutations; the initial audit read-only checks showed no change to counts at the sandbox path.
- **Mail proxy tests:** 45 checks pass in Debug and Release, including mocked delivery, rate limiting, loopback binding, idempotency, timeout handling and DPAPI.
- **Automated database safety:** The migration fixture contains case-variant duplicate accounts/order numbers and verifies all rows remain after upgrade and appear in the pre-upgrade backup. It then verifies that new conflicting writes and invalid relationships are rejected.

## Source review and manual UI status

All audited screens were inspected in source: `MainForm`, `LoginControl`, `RegisterControl`, `PasswordResetControl`, `EmailVerificationControl`, `ShopControl`, `OrdersControl`, `ContactControl`, `AccountControl`, `AdminOverviewControl`, `AdminCatalogControl`, `BannersControl`, `UsersControl`, `MessagesControl`, and `SettingsControl`. DataGridView styling, navigation guards, empty shop/cart text, control disposal, password confirmation, search bounds, and busy handlers were reviewed.

The second-pass desktop UI could not be exercised. The app launched against an isolated temporary database but no targetable window appeared in the automation inventory; no credentials or account-creation form were submitted. The earlier session visually observed the sign-in screen only. Source inspection does not establish that the screens render or navigate correctly at runtime.

Manual verification still required on the deployment machine:

1. Start with a backed-up copy of the real database and confirm the database path, active-admin count, schema version, existing duplicate emails/order numbers, and `PRAGMA foreign_key_check` results before applying v2.
2. Test first-admin setup with an operator-selected password, normal login, customer registration, reset/verification flows, and repeat bootstrap rejection.
3. Test customer and admin navigation, shop/cart/checkout, order lifecycle, each CRUD screen, messages, and settings at normal and high DPI and at the minimum supported window size.
4. Verify loading/button disable behavior, empty grids, confirmations, validation messages, database permission/lock failures, and real database responsiveness.
5. Configure a real mail account outside source control and send an explicitly chosen test message if live mail delivery is required.

## Deployment database and administrator findings

The application resolves SQLite from `TECHHUB_DATABASE_PATH` or the current Windows user's `%LOCALAPPDATA%\TechHub\techhub.db`. In this run, the environment resolved `%LOCALAPPDATA%` inside the Codex sandbox package directory, not to a deployment database. **Whether an administrator exists in the actual deployment database cannot be verified.**

On an isolated database, the setup screen condition is triggered when no active admin exists; `CreateInitialAdmin` uses the entered password through PBKDF2, writes its audit entry atomically, signs the returned object into a private in-memory session, and rejects a second bootstrap after an active admin exists. No real admin credentials were read, guessed, generated, or exposed.

## Files changed in the second pass

`MyForm/Data/AppDb.cs`, `MyForm/Services/AppService.cs`, `MyForm/MainForm.cs`, `MyForm/Helpers/Passwords.cs`, `MyForm/Helpers/Theme.cs`, `MyForm/Helpers/AppLog.cs`, `MyForm/UserControls/AccountControl.cs`, `AdminCatalogControl.cs`, `BannersControl.cs`, `ContactControl.cs`, `EmailVerificationControl.cs`, `LoginControl.cs`, `MessagesControl.cs`, `OrdersControl.cs`, `PasswordResetControl.cs`, `RegisterControl.cs`, `SettingsControl.cs`, `ShopControl.cs`, `UsersControl.cs`, and `MyForm/Validation/SelfTest.cs`.
