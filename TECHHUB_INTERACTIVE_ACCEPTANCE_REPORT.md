# TechHub Interactive Acceptance — Registration Checkpoint

**Date:** 2026-12-02  
**Current status:** PASS for the registration workflow and targeted admin login below; PARTIAL for complete application acceptance. Earlier blocked observations are retained as history after this checkpoint.  
**Build:** freshly built Release, zero warnings/errors.  
**Automated:** PASS — 247 application checks (211 existing + 36 registration checks); PASS — 45 mail proxy checks.

## Actual manual interactions with the Release application

Computer-use actions, screenshots and accessibility observations were used on the actual running WinForms process. Automated `SubmitAsync` checks are not counted as manual UI acceptance.

| Screen/function | Status | What was actually done and observed |
|---|---|---|
| Customer login screen, English/dark | PASS | Opened after process restart and entered the newly registered account; successful login returned to storefront. |
| Customer registration, English/light | PASS | Opened from Create an account; filled all fields; short matching passwords produced the exact inline English password message below Password, with all values retained. |
| Customer registration, Arabic/light | PASS | Changed language on the same populated form; existing password error translated to the requested Arabic text; no form reset. |
| Customer registration, Arabic/dark | PASS | Changed theme; password error remained readable and fields retained. Corrected both password fields, submitted the existing mixed-case email, and saw the exact Arabic duplicate-email error below Email. |
| Customer registration, English/dark | PASS | Changed language back; duplicate-email error became the exact English message and inputs remained. |
| Corrected retry on the same screen | PASS | Changed only the duplicate email to a new isolated address; submitted successfully without re-entering name/phone/address/password. |
| Account-created/mail-unavailable notice | PASS | Success notice appeared after registration; local email verification was reported unavailable. Acknowledged the notice and reached signed-in Shop. |
| Registration persistence after process restart | PASS | Closed app, reopened the same isolated SQLite database, logged in with uppercase email and exact password; identity, phone and delivery address persisted. |
| Signed-in Shop landing | PARTIAL | Reached and inspected after registration and after restart; product/cart/order operations were not exercised in this checkpoint. Product image regions were blank in this isolated store, so product-image acceptance is not established. |
| Primary-store admin login, Arabic/dark | PASS | Entered newly provisioned administrator credentials and reached admin overview with administrator identity/navigation. |
| Admin overview | PARTIAL | Dashboard loaded after actual login, displaying product/user/order counts. Catalog/users/orders/settings/inbox/report buttons were visible but not clicked; visibility is not functional acceptance. |
| Registration unexpected database error | NOT TESTED manually | PASS in automated real-control testing using a forced failure on a temporary SQLite database; no real-store error was injected. |
| Password empty/length/character boundaries | PARTIAL manually | Short password exercised manually; all specified invalid cases and exact 8/128 boundaries passed automated service/control checks. |
| Live email verification/reset delivery | NOT TESTED | Isolated store had no mail sender configuration; mock/unavailable-service behavior passed automated suites. |
| Checkout, inventory, orders, admin CRUD, reports, inbox, settings, full resizing | NOT TESTED in this checkpoint | Existing automated workflow checks passed; this targeted registration session does not establish complete manual acceptance. |

## Exact reproduction and observed behavior

1. Launch Release using isolated `%USERPROFILE%\AppData\Local\Temp\TechHub.RegistrationInteractive.20261202\store.db`.
2. Open Create an account, enter synthetic customer details and matching short passwords, then submit. Observe inline Password feedback without a technical dialog or lost data.
3. Switch Arabic and dark theme. Error text relocalizes and form inputs remain.
4. Correct password/confirmation, keep an existing email with different casing, and submit. Observe localized duplicate Email feedback; stale Password feedback clears.
5. Switch English, correct only Email, and submit. Account creation succeeds; because the isolated mail service is not configured, the success notice distinguishes account creation from email availability.
6. Acknowledge notice, observe customer identity/storefront, close app, restart and log in again. Persisted phone/address remain.
7. Separately, after the owner-requested primary-store account was safely provisioned, sign in with it and observe the administrator dashboard. No product/order/customer changes were made on the primary database.

## Bugs fixed and test-harness corrections

- Expected password/duplicate-email exceptions had no field identity and used modal error feedback. Added typed field validation and inline localized registration feedback; service validation and PBKDF2 retained.
- Prevented double submit, preserved inputs for correction, and separated unexpected system/database failures from expected input errors.
- Fixed the automated nested message-pump context restoration so successive real-control submissions run on the UI thread. This issue was in the test harness, not reproduced in the running application's normal message loop.
- Fixed read-only test hashing to permit the shared handles held by SQLite/database viewers; the real database remains unchanged by automated tests.

Language switching recreates the native WinForms window handle; the computer-use session reselected the new returned window after this happened. It was possible to continue and verify both languages. No customer-facing exception was observed.

## Data safety and remaining limitations

All automated registration writes and all manual customer writes used temporary isolated SQLite databases. The primary-store write was limited to the explicitly requested NEW administrator plus one audit entry, after a SQLite backup and a successful rehearsal on a separate snapshot. Fingerprints verified pre-existing records were unchanged during provisioning. Both service and actual WinForms admin login succeeded. Credentials are not included in project reports or source.

No commit or push was performed. Full-project manual acceptance remains PARTIAL. This update confirms registration and the targeted login checks only. See `TECHHUB_FINAL_AUDIT.md` for the 11 changed project files, exact build/test/run commands and root causes. The Release application was left open on the verified administrator overview.

---

## Historical interactive report (before this checkpoint)

# TechHub Interactive Acceptance Report

**Updated:** 2026-12-02  
**Current manual acceptance status:** BLOCKED — app window opened minimized and could not be interacted with  
**Application:** `MyForm\bin\Release\net8.0-windows\MyForm.exe`  
**Database scope:** Automated tests use temporary SQLite files and a snapshot of the existing database; they do not write to the original.

## Scope

The latest work replaced the business data layer and removed the ADO.NET demonstration screen. The Release build and automated integration suites were run after that change. The app was launched with the new isolated database at `%USERPROFILE%\AppData\Local\Temp\TechHub.AdoNetUi.28117dea86aa49938f8ef7fbf3e8ff2e\store.db`, but the desktop reported its window minimized, and the computer-use interface could not retrieve a usable window state. No screen was manually exercised. This report separates automated service verification from manual screen verification.

An earlier UI checkpoint visually inspected the pre-migration login page in Arabic/English and light/dark themes and observed clipped English hero copy at a windowed size. Those observations predate this migration and are not current-build acceptance results. The current login and all signed-in pages below remain unverified manually.

## Manual screen and workflow results

| Screen / functionality | Status for current ADO.NET build | Evidence / limitation |
|---|---|---|
| Release app process and login/setup page | PARTIAL | The Release executable launched against the isolated temporary DB; its window remained minimized and no visual page check was possible. |
| Arabic/English layout and light/dark themes | NOT TESTED | Prior screenshots were from the pre-migration build. |
| Customer registration and login | NOT TESTED manually | Service-level automated integration tests passed. |
| Shop browsing, search, filters, product details/images | NOT TESTED manually | Service-level product/category/search/image checks passed. |
| Cart add/change/remove | NOT TESTED manually | Cart remains the existing in-memory UI object; current controls were not exercised. |
| Checkout and order persistence | NOT TESTED manually | Automated checkout, order detail, rollback, stock change, and reopened-connection checks passed. |
| Customer account/profile/order history/contact | NOT TESTED manually | Automated service checks passed for profile, addresses, history permissions, messages, and reset. |
| Admin dashboard/catalog/categories/inventory | NOT TESTED manually | Automated service checks passed for metrics, product/category CRUD, and stock. |
| Admin customers/users/roles | NOT TESTED manually | Automated user/role/session checks passed. |
| Admin orders/reports/settings/inbox/banners | NOT TESTED manually | Automated service checks passed for order status, metrics, settings, messages, and banners. |
| Persistence after restarting the WinForms process | NOT TESTED manually | Persistence was verified after reopening SQLite connections; a UI process restart was not performed. |
| Live email delivery | NOT TESTED | Tests used cancellation and unavailable-delivery paths; no real message was sent. |
| ADO.NET demonstration page | REMOVED | Real business workflows now use ADO.NET; the demo page and demo database service code are removed from the project. |

## Automated validation (not manual UI testing)

- Release solution build: **PASS**, zero warnings and zero errors.
- TechHub ADO.NET application self-test: **PASS**, 211 checks. Writes use new temporary workflow databases; existing-store initialization is tested on a distinct SQLite snapshot.
- Local mail proxy self-test: **PASS**, 45 checks.
- Source and Release dependency scans: **PASS**, no active EF Core, `DbContext`, `DbSet`, `SaveChanges`, or `AppDb` references.
- The snapshot test compares record counts for users, products, orders, order items, and messages and checks that the source database file hash is unchanged.

## Commands run

```powershell
dotnet build MyForm.sln --configuration Release
dotnet MyForm\bin\Release\net8.0-windows\MyForm.dll --self-test $env:TEMP\TechHub.AdoNetFinalReports
dotnet TechHub.LocalMailProxy\bin\Release\net8.0-windows\TechHub.LocalMailProxy.dll --self-test
```

## Remaining risks before discussion

The screens have not been manually smoke-tested against the migrated data layer. Before the discussion, launch the current Release build against a disposable store database and exercise customer registration/login, product browsing/filtering, cart changes, checkout/order history, profile navigation, then admin product/category/inventory/user/order/settings/inbox/report navigation. Verify the order and stock change in SQLite and relaunch the app to check process-restart persistence. Record each observed result in this report. Keep all checkout and admin changes on the disposable database. Do not claim a screen passes until it has been visibly exercised.
