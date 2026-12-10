# TechHub Desktop

TechHub is a local Windows storefront for electronics, built with C#/.NET 8 Windows Forms, `Microsoft.Data.Sqlite`, and direct ADO.NET. `MainForm` is the only application form; login, registration, store, account, order, catalog, user, inbox, settings, and banner screens are `UserControl`s hosted inside it. No cloud database or external backend is required.

## Database architecture

All application business data access is implemented with `SqliteConnection`, parameterized `SqliteCommand` statements, `SqliteDataReader` mappings, and `SqliteTransaction` for multi-step updates. Schema setup, version upgrades, first-run seed data, snapshots, and email-delivery audit records also use `Microsoft.Data.Sqlite`. The app has no EF Core package or `DbContext`.

`MyForm\Services\AppService.cs` implements authentication, role checks, products, categories, profiles, checkout, stock, orders, customers, settings, support messages, reports, banners, and audit records. `MyForm\Data\SqliteDatabase.cs` opens connections, initializes the schema, and creates snapshots. The shopping cart remains an in-memory session object as before; checkout writes the order header, lines, saved address, and stock change together in one transaction.

Existing database files continue using the same SQLite path and existing table names. A schema upgrade snapshots an existing database before changing it. The integration self-test first copies the current database to a new temporary file, applies schema initialization to that copy, and compares key record counts; the source database is never passed through the upgrade path by the test.

## Build and run

Use Windows with the .NET 8 Desktop Runtime and a .NET SDK that supports building .NET 8. In Visual Studio, install the .NET desktop development workload, open `MyForm.sln`, select `MyForm` as the startup project and press F5. The first launch runs the embedded `MyForm/Data/schema.sql`, applies migrations and seeds the SQLite database automatically.

From PowerShell in this folder:

```powershell
.\build.ps1
```

The script restores dependencies, builds the solution in Release mode, then bundles the local email proxy beside the desktop app. Start `MyForm\bin\Release\net8.0-windows\MyForm.exe`. Run from source with `dotnet run --project MyForm\MyForm.csproj`.

The first launch displays setup so you can create the first administrator account. There is no default password. Customers register from the sign-in screen. A new database receives sample categories and products. Existing data lives in `%LOCALAPPDATA%\TechHub\techhub.db` under the current Windows user.

Local SQLite databases and credentials are intentionally excluded from this repository. To create an isolated preview after building, run:

```powershell
$previewDatabase = Join-Path $PWD 'TestData\Admin-Preview\TechHub-Demo\techhub.db'
& '.\MyForm\bin\Release\net8.0-windows\MyForm.exe' --create-demo-accounts $previewDatabase
```

Use a new path: this command refuses to overwrite a database. It prints newly generated demo credentials. Then run `Open-TechHub-Admin-Preview.cmd`. Preview accounts work only in that separate database. For the regular store, create your own administrator during first-run setup.

## Customer features

- Product search, category filters, local product photography, promotional store banner, and stock-aware cart.
- Checkout saves the order and its items transactionally, reserves inventory, applies shipping rules, and accepts cash on delivery.
- Account details include name, email, Egyptian mobile number, password, and saved delivery address. Email changes require a new verification code.
- Email verification and password reset use single-use, expiring codes stored only as SHA-256 hashes. Password reset has rate limits and does not reveal whether an email is registered.
- Order history, support messages, and order status updates.

## Administrator features

- Overview metrics, searchable/filterable order desk, safe order status changes, and inventory restoration on eligible cancellations.
- Product and category creation, editing, image upload, stock controls, archive/delete behavior, and promotional banner management.
- User creation/editing, role and activation filters, administrator promotion, password reset, and audit records. The last active administrator cannot be demoted or disabled.
- Search and status/unread filters in the support inbox, read tracking, and email replies.
- Shipping thresholds, sender details, administrator notifications, local proxy controls, and one-time test mail to a chosen address.

## Order tracking and reports

The order tracking module below runs independently of the email service and its credentials.

### Demonstrate TCP order tracking

1. Start TechHub and sign in as an administrator. Open **Tracking server**, leave the port at **47832**, and select **Start server**. Keep this screen open. It shows the listening address, connected clients and activity log.
2. Launch the same TechHub executable twice more on this computer, using the same Windows user and SQLite database. Each window is a separate client. Sign in to both. For sample requests, place an order in the shop, or choose an existing order in **My orders** or **Orders desk** and select **Track an order**.
3. On each client's **Track an order** screen, use **127.0.0.1** or **localhost**, enter the server port, and select **Connect**. Enter an order number and select **Request status** repeatedly. Replies show the current SQLite order status. Customers can track their own orders, and administrators can track any order.
4. Disconnect one client and send another request from the other. Stop the server with the remaining client connected, then restart on the same port and reconnect. Changing the port requires updating each client. Leaving the server or client screen, signing out, or closing the window ends that screen's session.

The server uses `TcpListener.AcceptTcpClientAsync` and an independent task for each client. Messages use a four-byte big-endian length followed by UTF-8 data. One receive loop per connection reads complete frames and sends replies in order. A lock protects the list of active clients. Network callbacks use `BeginInvoke` to update WinForms. Tracking uses a short-lived, single-use permit tied to the signed-in user and order. Both applications run on IPv4 loopback and share the same local TechHub database.

### Demonstrate background export and cancellation

Sign in as an administrator, open **Order report**, choose **Export orders CSV**, and select a destination. The report includes every order in a consistent SQLite snapshot, with its number, date, status and total in EGP. A background `Thread` streams the rows into a temporary file. `IProgress<T>` and `Progress<T>` update the progress bar and row counts on the UI thread. Choose **Cancel export** during a run, then start another export. Leaving the screen also requests cancellation. The target file is replaced only when the export completes. Reports with few orders may finish before a click. The self-test exercises cancellation after writing a row and verifies that a previous file survives.

### Charts (GDI+)

The administrator **Overview** screen draws a bar chart of orders per status with GDI+ (`OrderStatusChart.OnPaint`), using live counts from SQLite. **Refresh overview** reloads it on a background task.

**Slow demo mode** on the Order report screen pauses the export worker thread briefly after each row, so progress and cancellation can be observed with a small database. It is off by default and the progress values remain the real row counts.

## Local Brevo mail service

The separate `TechHub.LocalMailProxy` service listens only on `127.0.0.1:47831`. It validates sender and recipient fields, limits request size and delivery rate, requires a DPAPI-protected bearer token, guards origins, applies an idempotency ledger, and forwards accepted messages to Brevo over HTTPS. It does not log email contents or credentials.

In TechHub **Settings**, choose **Configure Brevo** and enter the verified sender and API key in the opened local service window. The key is hidden while typing and protected with Windows DPAPI for the current Windows user. TechHub starts the service at application startup after setup; the Settings page can also start, stop, and check it. Select a destination and send one test message to verify delivery. Real delivery requires a valid Brevo account, internet access, an API key, and a verified sender. This rebuild does not claim that live Brevo delivery is working until a test is accepted by Brevo.

For terminal setup, start the service with `dotnet run --project TechHub.LocalMailProxy\TechHub.LocalMailProxy.csproj -- configure`. Start it manually with `dotnet run --project TechHub.LocalMailProxy\TechHub.LocalMailProxy.csproj`. To stop a manually started service, use Ctrl+C or the authenticated **Stop service** control in TechHub Settings.

## Data safety and upgrades

Before the first schema upgrade, TechHub makes a SQLite backup beside the database named `techhub.pre-v2-<timestamp>.db`. The upgrade adds missing fields and local mail tables transactionally, preserves existing records, and fills image paths and mail endpoints with safe defaults. App self-tests run against a copied database and isolated temporary workflow databases; they do not send real email or alter the user's stored records.

## Validation

```powershell
dotnet MyForm\bin\Release\net8.0-windows\MyForm.dll --self-test ValidationResults
dotnet TechHub.LocalMailProxy\bin\Release\net8.0-windows\TechHub.LocalMailProxy.dll --self-test
```

The app self-test covers ADO.NET schema initialization, legacy database upgrade and backup, parameterized SQL and injection resistance, product/category/user/settings/message/banner CRUD, authorization, password reset and email verification, checkout and stock rollback, order status, persistence across reopened connections, local images, and a snapshot of the existing database. The mail-proxy self-test covers DPAPI, request validation, loopback-only service startup/shutdown, local authentication/rate guards, mocked Brevo acceptance/rejection/network errors/timeouts, and an unavailable proxy. No test sends real email.

Product photography and the store hero banner are in `MyForm\Resources\Images`. Uploaded images and settings are stored under `%LOCALAPPDATA%\TechHub`.

## GitHub source distribution

This repository contains the current source, solution/projects, resource images, build script and tests. Local SQLite databases, backup archives, build output, IDE state, logs, private mail configuration and account credentials are excluded. Existing repository history is preserved; historical ZIP/RAR uploads are removed from the current tree in favor of the inspectable source files.

Windows 10/11 and the .NET 8 SDK are required to build and run the checks. Run `dotnet build MyForm.sln --configuration Release`, or `./build.ps1` to also bundle the local mail proxy. An application copied without the SDK requires the .NET 8 Desktop Runtime. Configure email locally; no live mail credentials or administrator password are shipped.
