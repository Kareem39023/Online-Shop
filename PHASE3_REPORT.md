# TechHub Phase 3 report

Date: 2026-11-27

> Historical Phase 3 report. Its statement that EF Core remains in place predates the direct ADO.NET migration completed on 2026-12-02. See [TECHHUB_FINAL_AUDIT.md](TECHHUB_FINAL_AUDIT.md) for current database architecture.

## Result

The reusable theme and localization foundation is implemented in the existing .NET 8 WinForms application. MainForm still hosts the existing UserControls, EF Core and SQLite remain in place, and no database schema change was made. The source builds in Debug and Release at the project level, and automated regression checks pass.

**Readiness: the bilingual login and registration layouts have now been visually checked, and the focused customer/admin demo accounts are ready in a separate database. Broader workflow and DPI acceptance remains pending.**

## Design and theme changes

- Replaced scattered palette use with a shared `Theme` helper containing Light and Dark palettes, reusable labels, inputs, buttons, cards, and form-field helpers.
- Applying a theme now recurses through existing controls and styles controls added later. Buttons, inputs, labels, DataGridViews, selection colors, borders, row heights, alternating rows, padding, and alignment share the same palette and typography.
- Added reusable DataGridView empty-state labels. Current grid screens use the shared professional header, cell, and RTL styling.
- Added a theme toggle to the main application toolbar and theme/language selectors to Settings. Theme and language are saved independently in `preferences.json` beside the configured application data directory using a temporary-file replacement; this does not require a database migration.
- MainForm remains the navigation host. The existing pages remain UserControls. The minimum window size was reduced and the login, registration, and shop layouts adapt their fields and filters to available width.
- Theme switching does not rebuild the active page, so unsaved form values and current navigation state remain in place.

## Localization changes

- Added `Strings.resx` and `Strings.ar.resx` with 385 matching keys. `Localization` uses `ResourceManager`, explicit culture formatting, registered ComboBox display values, and safe message formatting for dynamic text.
- Arabic selects RTL direction, right-aligned text, mirrored horizontal flow, and Arabic/Egypt formatting culture. English selects LTR and English/US formatting culture. Product names, user-entered text, database values, and internal identifiers are preserved as data.
- The language toggle is available in the main toolbar. Settings exposes the same language choice.
- Validation and confirmation messages, navigation labels, common placeholders, status labels, empty states, table headers, and authentication text use the shared resource catalog.

## Screens updated

- `MainForm`: persisted preferences, toolbar toggles, RTL-aware navigation, responsive minimum size, and a safe startup-error page.
- Authentication: `LoginControl`, `RegisterControl`, `PasswordResetControl`, and `EmailVerificationControl` use shared theme styling, password visibility controls where passwords are entered, and disabled submit buttons while work is pending. Login, account creation, password reset, and verification database work now run off the UI thread.
- Customer pages: `ShopControl` has debounced asynchronous product search, product image cards, stock state, cart checkout work off the UI thread, and an empty state. `OrdersControl` has asynchronous search/detail loading and shared grid styling. `AccountControl` and `ContactControl` use the common inputs, feedback, and password visibility pattern.
- Administrator pages: `AdminOverviewControl` loads metrics asynchronously and provides refresh feedback. Catalog, users, messages, banners, and orders use the centralized grid styling and bilingual labels. User search, inbox search/detail work, and account writes use background tasks with stale-result protection where applicable.
- `SettingsControl` retains its existing store and mail-service capabilities and now also saves theme and language preferences.
- `LoginControl` hero content now uses an auto-sized table layout instead of fixed label coordinates. Customer registration uses compact, stacked, scrollable fields with a smaller responsive card; all registration actions fit in the tested window. Language changes update existing controls without rebuilding customer/admin navigation or querying unread-message counts.
- Added an isolated demo database with one generated admin and one generated customer. Passwords are generated at creation time, hashed by the existing PBKDF2 service, printed once to the local command output, and kept out of source files and demo documentation. `Open-TechHub-Demo.cmd` runs TechHub against this demo database; the usual local database remains untouched.

## Files changed

- `MyForm.sln` — removed an invalid leading blank line from the solution header.
- `MyForm/Helpers/Theme.cs`
- `MyForm/Helpers/Localization.cs`
- `MyForm/Helpers/UserPreferences.cs`
- `MyForm/Resources/Strings.resx`
- `MyForm/Resources/Strings.ar.resx`
- `MyForm/MainForm.cs`
- `MyForm/UserControls/AccountControl.cs`
- `MyForm/UserControls/AdminCatalogControl.cs`
- `MyForm/UserControls/AdminOverviewControl.cs`
- `MyForm/UserControls/BannersControl.cs`
- `MyForm/UserControls/ContactControl.cs`
- `MyForm/UserControls/EmailVerificationControl.cs`
- `MyForm/UserControls/LoginControl.cs`
- `MyForm/UserControls/MessagesControl.cs`
- `MyForm/UserControls/OrdersControl.cs`
- `MyForm/UserControls/PasswordResetControl.cs`
- `MyForm/UserControls/RegisterControl.cs`
- `MyForm/UserControls/SettingsControl.cs`
- `MyForm/UserControls/ShopControl.cs`
- `MyForm/UserControls/UsersControl.cs`
- `MyForm/Validation/SelfTest.cs`
- `MyForm/DemoAccountBootstrap.cs`
- `Open-TechHub-Demo.cmd`
- `TestData/TechHub-Demo/README.md`
- `TestData/TechHub-Demo/techhub.db` — isolated synthetic demo data only
- `TestData/Phase3SeedCheck/TechHub-Demo/techhub.db` — isolated temporary seed/idempotency verification database; not used by the demo launcher

No EF model, migration, SQLite schema, service authorization rule, or business record was intentionally changed for this phase.

## Build and automated test results

- WinForms Debug build: passed, 0 warnings and 0 errors.
- WinForms Release build: passed, 0 warnings and 0 errors, using the separate output folder `MyForm/bin/Phase3Release/net8.0-windows`.
- Mail proxy Release build: passed, 0 warnings and 0 errors.
- Application self-test: 161 checks passed, including the previous 123 regression checks plus theme/language preference round trips, all four language/theme combinations, placeholder and accessibility translation, preservation of typed text, translated validation messages, localized dynamic unread counts, and repeated language-change completion.
- Mail proxy self-test: 45 checks passed.
- The application self-test ran against the current default local database at `%LOCALAPPDATA%\TechHub\techhub.db` and asserted that user, product, order, and message record counts remained unchanged. Admin presence and password hashes were not inspected. Workflow and migration tests use isolated temporary databases. Demo credentials are stored only in the separate synthetic demo database.

The standard Release script restored packages and built the proxy, but its default WinForms output copy failed because the existing `MyForm/bin/Release/.../TechHub.LocalMailProxy.Security.dll` was locked. The WinForms Release project then built cleanly to the separate output folder above. Direct solution-level restore/build also returned failure without an MSBuild diagnostic (0 warnings, 0 errors); each required project was built directly instead. These are environment/build orchestration limitations, not successful solution-level verification.

## Known limitations

- Interactive inspection of the isolated demo confirmed that the login hero no longer overlaps, Arabic login and registration render in RTL, the phone label is translated, all registration fields and actions fit in the tested window, and switching Arabic/English returns to the same registration page without a loading state. Sign-in submission, registration submission, checkout, admin CRUD, resizing, and DPI workflows were not completed interactively.
- No screenshot artifact was written to the project. The screen snapshots were inspected in-session.
- Arabic text resource lookup, culture selection, alignment, and RTL flow have automated coverage. Arabic glyph shaping, clipping, and natural reading order still need visual confirmation on Windows at supported DPI settings.
- Some catalog/banner/settings initialization and CRUD paths still perform synchronous local service calls. Search-heavy product, order, inbox, and user workflows and the major authentication/checkout paths were moved off the UI thread, but a full large-database responsiveness pass remains.
- Several administrator editor forms retain fixed-width controls inside scrollable panels. Their fit at narrow display sizes and 125%/150% scaling remains a manual check.
- The real local application's administrator presence was not inspected or changed. Demo credentials are valid only when launched through `Open-TechHub-Demo.cmd`, which points at the separate `TestData/TechHub-Demo/techhub.db` file.
- Preference-file permissions and behavior with a deployed installation directory have not been confirmed.
