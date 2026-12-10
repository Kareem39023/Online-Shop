using Microsoft.Data.Sqlite;
using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;
using System.Security.Cryptography;
using System.Text;

namespace MyForm.Validation;

/// <summary>ADO.NET integration checks. Every write is directed to a newly-created temporary SQLite file.</summary>
public static class SelfTest
{
    public static int Run(string? outputDirectory)
    {
        ApplicationConfiguration.Initialize();
        var results = new List<string>();
        void Check(bool passed, string description)
        {
            string line = (passed ? "PASS: " : "FAIL: ") + description;
            results.Add(line); Console.WriteLine(line);
            if (!passed) throw new InvalidOperationException(description);
        }
        string? oldPath = Environment.GetEnvironmentVariable("TECHHUB_DATABASE_PATH");
        string root = Path.Combine(Path.GetTempPath(), "TechHub.AdoNetSelfTest." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", Path.Combine(root, "service-tests.db"));
        try
        {
            ExercisePresentationPreferences(Check, root);
            SqliteDatabase.Initialize();
            ExerciseSchema(Check);
            ExerciseStartupFailures(Check, root);
            RegistrationTests.Run(Check);
            OrderDesktopTests.Run(Check, root);
            // Headless integration tests have no WinForms message loop. Form construction above
            // can install a UI synchronization context; asynchronous checks must not capture it.
            SynchronizationContext.SetSynchronizationContext(null);
            Application.ExitThread();
            ExercisePasswordHelpers(Check);
            ExerciseWorkflows(Check).GetAwaiter().GetResult();
            AdoNetRegressionTests.Run(Check).GetAwaiter().GetResult();
            ExerciseInitialAdminAtomicity(Check, root);
            ExerciseLegacyMigration(Check, root);
            ExerciseOriginalDatabaseSnapshot(Check, root, oldPath);
            WriteReport(outputDirectory, results);
            Console.WriteLine($"SUCCESS: {results.Count} ADO.NET application checks passed. Test database: {SqliteDatabase.DatabasePath}");
            return 0;
        }
        catch (Exception ex)
        {
            results.Add("ERROR: " + ex.GetType().Name + ": " + ex.Message);
            WriteReport(outputDirectory, results);
            Console.Error.WriteLine(ex.GetType().Name + ": " + ex.Message + (ex.InnerException is null ? "" : " | inner: " + ex.InnerException.Message));
            return 1;
        }
        finally
        {
            Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", oldPath);
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static void ExerciseSchema(Action<bool, string> check)
    {
        check(File.Exists(SqliteDatabase.DatabasePath), "A clean local database is created at the configured ADO.NET path");
        check(SqliteDatabase.ReadSchemaVersion() == SqliteDatabase.CurrentSchemaVersion, "New database records the supported schema version");
        using var c = SqliteDatabase.OpenConnection();
        check(ScalarInt(c, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%';") == 14, "All 13 business tables and the schema-version table are initialized");
        check(ScalarInt(c, "SELECT COUNT(*) FROM Roles WHERE lower(Name) IN ('admin','customer');") == 2, "Administrator and customer roles are initialized");
        check(ScalarInt(c, "SELECT COUNT(*) FROM Settings;") == 1, "Default store settings are initialized");
        check(ScalarInt(c, "SELECT COUNT(*) FROM Categories;") == 4 && ScalarInt(c, "SELECT COUNT(*) FROM Products;") == 4, "Default categories and products are initialized");
        int foreignKeys = 0;
        foreach (string table in new[] { "Users", "Addresses", "Products", "Orders", "OrderItems", "SecurityTokens" })
        {
            using var command = c.CreateCommand(); command.CommandText = $"PRAGMA foreign_key_list(\"{table}\");";
            using var reader = command.ExecuteReader(); while (reader.Read()) foreignKeys++;
        }
        check(foreignKeys == 6, "Core relationships are declared as SQLite foreign keys");
        bool invalidCategoryRejected = false, negativeStockRejected = false;
        using (var command = c.CreateCommand())
        {
            command.CommandText = "INSERT INTO Products(Name,CategoryId,Price,Stock,Description,Active,ImagePath) VALUES($name,$category,$price,$stock,$description,1,'');";
            command.Parameters.AddWithValue("$name", "invalid relation"); command.Parameters.AddWithValue("$category", int.MaxValue);
            command.Parameters.AddWithValue("$price", 1m); command.Parameters.AddWithValue("$stock", 1); command.Parameters.AddWithValue("$description", "");
            try { command.ExecuteNonQuery(); } catch (SqliteException) { invalidCategoryRejected = true; }
        }
        using (var command = c.CreateCommand())
        {
            command.CommandText = "INSERT INTO Products(Name,CategoryId,Price,Stock,Description,Active,ImagePath) VALUES($name,$category,$price,$stock,$description,1,'');";
            command.Parameters.AddWithValue("$name", "negative stock"); command.Parameters.AddWithValue("$category", ScalarInt(c, "SELECT Id FROM Categories ORDER BY Id LIMIT 1;"));
            command.Parameters.AddWithValue("$price", 1m); command.Parameters.AddWithValue("$stock", -1); command.Parameters.AddWithValue("$description", "");
            try { command.ExecuteNonQuery(); } catch (SqliteException) { negativeStockRejected = true; }
        }
        check(invalidCategoryRejected && negativeStockRejected, "Foreign-key and non-negative stock constraints reject invalid SQLite writes");
        check(string.Equals(ScalarString(c, "PRAGMA integrity_check;"), "ok", StringComparison.OrdinalIgnoreCase), "Initialized SQLite database passes integrity_check");
        var service = new AppService();
        int products = service.Products().Count;
        SqliteDatabase.Initialize();
        check(service.Products().Count == products && ScalarInt(c, "SELECT COUNT(*) FROM Orders;") == 0, "Repeated initialization preserves existing test records without duplicates");
    }

    private static void ExercisePasswordHelpers(Action<bool, string> check)
    {
        string modern = Passwords.Hash("TechHub123");
        check(Passwords.Verify("TechHub123", modern, out bool upgrade) && !upgrade, "PBKDF2 password hashes verify without downgrade");
        check(!Passwords.Verify("wrong-password", modern, out _), "Incorrect passwords are rejected");
        string legacy = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("Legacy123")));
        check(Passwords.Verify("Legacy123", legacy, out bool legacyUpgrade) && legacyUpgrade, "Legacy SHA-256 passwords are detected for safe login upgrade");
        bool weakRejected = false; try { Passwords.Validate("123"); } catch (InvalidOperationException) { weakRejected = true; }
        check(weakRejected, "Weak passwords are rejected");
        bool overlongRejected = false; try { Passwords.Validate(new string('a', 128) + "1"); } catch (InvalidOperationException) { overlongRejected = true; }
        check(overlongRejected, "Passwords longer than the supported limit are rejected");
        check(new AppSetting().EmailServiceUrl.StartsWith("http://127.0.0.1:", StringComparison.Ordinal), "Default mail endpoint is restricted to loopback");
        check(typeof(Program).Assembly.GetTypes().Count(t => t.IsClass && !t.IsAbstract && t.IsSubclassOf(typeof(Form))) == 1, "MainForm remains the application's only Form");
        check(!ContainsMailKeyMarker(), "No mail API key marker is embedded in source");
    }

    private static async Task ExerciseWorkflows(Action<bool, string> check)
    {
        void Expect<TException>(Action action, string label) where TException : Exception
        {
            bool rejected = false; try { action(); } catch (TException) { rejected = true; }
            check(rejected, label);
        }

        var app = new AppService();
        check(app.NeedsSetup, "A fresh database requires initial administrator setup");
        User admin = app.CreateInitialAdmin("Test Administrator", "admin@example.test", "01000000010", "Admin123");
        User adminLogin = app.Login(admin.Email, "Admin123") ?? throw new InvalidOperationException("Initial administrator login failed.");
        check(adminLogin.PasswordHash.Length == 0 && app.IsAdmin(adminLogin), "Administrator login returns no password hash and role is enforced");
        check(!app.NeedsSetup, "Initial administrator setup completes");
        Expect<InvalidOperationException>(() => app.CreateInitialAdmin("Second", "second@example.test", "01000000011", "Second123"), "A second initial administrator is rejected");

        User customer = app.Register("Test Customer", "customer@example.test", "01000000012", "Customer123", "1 Example Street");
        User customerLogin = app.Login(customer.Email.ToUpperInvariant(), "Customer123") ?? throw new InvalidOperationException("Customer login failed.");
        check(customerLogin.PasswordHash.Length == 0 && !app.IsAdmin(customerLogin), "Customer registration and case-insensitive login preserve role separation");
        check(app.PrimaryAddress(customerLogin) == "1 Example Street", "Registration address persists through ADO.NET");
        bool verificationSent = await app.RequestEmailVerificationAsync(customerLogin.Id, customerLogin, new CancellationToken(true));
        await app.RequestEmailVerificationForAddressAsync(customerLogin.Email, new CancellationToken(true));
        check(!verificationSent && ReadInt("SELECT COUNT(*) FROM SecurityTokens WHERE UserId=$id AND Purpose='EmailVerification';", ("$id", customer.Id)) == 1, "Verification requests are rate-limited and safely report unavailable local email");
        Expect<InvalidOperationException>(() => app.Register("Duplicate", "CUSTOMER@example.test", "01000000013", "Duplicate123", ""), "Duplicate normalized email is rejected");
        Expect<UnauthorizedAccessException>(() => app.SaveSettings(new AppSetting(), customerLogin), "Customer cannot use administrator settings operations");

        var visibleCategories = app.Categories();
        check(visibleCategories.Count == 4 && app.Products().Count == 4, "Store categories and active product listing load from SQLite");
        check(app.Products(search: "Wireless").Count == 1, "Product search is applied through parameterized SQL");
        check(app.Products(search: "' OR 1=1 --").Count == 0, "SQL-like search input remains a literal parameter");
        check(app.Products(categoryId: visibleCategories.First(x => x.Name == "Audio").Id).Count == 2, "Category filtering returns only matching products");
        Expect<UnauthorizedAccessException>(() => app.Products(includeInactive: true), "Inactive product listing requires an administrator");

        var category = new Category { Name = "ADO.NET Workflow Category" };
        app.SaveCategory(category, adminLogin);
        category = app.Categories().Single(x => x.Name == "ADO.NET Workflow Category");
        check(category.Id > 0, "Category INSERT persists a generated identifier");
        category.Name = "ADO.NET Updated Category"; app.SaveCategory(category, adminLogin);
        check(app.Categories().Any(x => x.Id == category.Id && x.Name == category.Name), "Category UPDATE persists changes");
        Expect<InvalidOperationException>(() => app.SaveCategory(new Category { Name = category.Name.ToLowerInvariant() }, adminLogin), "Case-insensitive duplicate categories are rejected");

        var product = new Product { Name = "ADO.NET Test Product", CategoryId = category.Id, Price = 125.25m, Stock = 5, Description = "Temporary integration item", Active = true };
        string imagePath = Path.Combine(AppContext.BaseDirectory, "Resources", "Images", "Products", "keyboard.png");
        if (File.Exists(imagePath))
        {
            product.ImagePath = app.SaveProductImage(imagePath, adminLogin);
            string bannerImagePath = app.SaveBannerImage(imagePath, adminLogin);
            check(File.Exists(Path.Combine(SqliteDatabase.DataDirectory, product.ImagePath)) && File.Exists(Path.Combine(SqliteDatabase.DataDirectory, bannerImagePath)), "Authorized product and banner images are stored under the isolated data directory");
        }
        else check(false, "Release output contains the image used by upload tests");
        app.SaveProduct(product, adminLogin);
        product = app.Products("ADO.NET Test Product").Single();
        check(product.Id > 0 && product.Price == 125.25m && product.Stock == 5, "Product INSERT preserves decimal price and stock");
        product.Price = 130.75m; product.Stock = 6; app.SaveProduct(product, adminLogin);
        check(app.Products("ADO.NET Test Product").Single().Price == 130.75m, "Product UPDATE persists edited values");
        check(app.Products(categoryId: category.Id).Single().Id == product.Id, "New product appears in the selected category");
        Expect<InvalidOperationException>(() => app.SaveProduct(new Product { Name = "Invalid", CategoryId = -1, Price = 1, Stock = 1 }, adminLogin), "Invalid product category is rejected");
        Expect<InvalidOperationException>(() => app.DeleteCategory(category.Id, adminLogin), "Referenced categories cannot be deleted");
        var disposableCategory = new Category { Name = "Physical delete test category" }; app.SaveCategory(disposableCategory, adminLogin);
        disposableCategory = app.Categories().Single(x => x.Name == disposableCategory.Name);
        var disposableProduct = new Product { Name = "Physical delete test product", CategoryId = disposableCategory.Id, Price = 10, Stock = 1, Active = true };
        app.SaveProduct(disposableProduct, adminLogin); disposableProduct = app.Products(disposableProduct.Name).Single();
        app.DeleteProduct(disposableProduct.Id, adminLogin);
        check(!app.Products(disposableProduct.Name, includeInactive: true, actor: adminLogin).Any(), "Products without order history are physically deleted");
        app.DeleteCategory(disposableCategory.Id, adminLogin);
        check(!app.Categories().Any(x => x.Id == disposableCategory.Id), "Unreferenced category DELETE persists");

        var settings = app.Settings(adminLogin);
        settings.ShippingFee = 85; settings.FreeShippingOver = 1000; settings.LowStockThreshold = 3;
        app.SaveSettings(settings, adminLogin);
        check(app.Settings().ShippingFee == 85 && app.Settings(adminLogin).LowStockThreshold == 3, "Settings UPDATE persists shipping and inventory values");
        Expect<InvalidOperationException>(() => app.SaveSettings(new AppSetting { ShippingFee = -1 }, adminLogin), "Invalid settings values are rejected before writing");

        var initialOverview = app.GetAdminOverview(adminLogin);
        check(initialOverview.ActiveProducts >= 5 && initialOverview.ActiveUsers >= 2 && initialOverview.LowStock == app.LowStockCount(adminLogin), "Admin dashboard metrics read SQLite product, user, order, and stock data");
        check(app.UserRoles(adminLogin).Count >= 2 && app.RoleName(customer.RoleId) == "Customer", "Role list and role-name lookup use ADO.NET");
        check(app.Users("customer@example", adminLogin).Any(x => x.Id == customer.Id && x.PasswordHash.Length == 0), "Admin user search omits stored password hashes");

        var addedUser = app.SaveUserAsAdmin(0, "Managed Customer", "managed@example.test", "01000000014", false, true, "Managed123", adminLogin);
        check(addedUser.Id > 0 && app.RoleName(addedUser.RoleId) == "Customer", "Admin creates a customer account with a hashed password");
        addedUser = app.SaveUserAsAdmin(addedUser.Id, "Managed Customer Updated", "managed@example.test", "01000000014", false, true, null, adminLogin);
        check(app.Users("managed", adminLogin).Single().FullName == "Managed Customer Updated", "Admin updates an existing account without replacing its password");
        app.UpdateUserRole(addedUser.Id, true, adminLogin);
        check(app.RoleName(app.Users("managed", adminLogin).Single().RoleId) == "Admin", "Admin promotes a user through a transaction");
        app.UpdateUserRole(addedUser.Id, false, adminLogin);
        app.ToggleUser(addedUser.Id, adminLogin);
        check(!app.Users("managed", adminLogin).Single().Active, "Admin deactivation persists and remains searchable");
        app.ToggleUser(addedUser.Id, adminLogin);
        check(app.Users("managed", adminLogin).Single().Active, "Admin reactivation persists");
        Expect<InvalidOperationException>(() => app.UpdateUserRole(adminLogin.Id, false, adminLogin), "An administrator cannot change their own role");

        app.UpdateProfile(customerLogin, "Updated Customer", customerLogin.Email, customerLogin.Phone, "Customer456", "2 Updated Street");
        check(customerLogin.FullName == "Updated Customer" && app.PrimaryAddress(customerLogin) == "2 Updated Street" && app.IsAuthenticated(customerLogin), "Profile and address UPDATE keep the authenticated session valid");
        check(app.Login(customer.Email, "Customer123") is null && app.Login(customer.Email, "Customer456") is not null, "Profile password change updates the stored hash");
        var passwordChangedLogin = app.Login(customer.Email, "Customer456")!;
        Expect<InvalidOperationException>(() => app.UpdateProfile(passwordChangedLogin, "", customer.Email, customer.Phone, null), "Profile validation prevents empty required names");

        string verificationCode = "integration-verification-code";
        InsertToken(customer.Id, "EmailVerification", Hash(verificationCode), DateTime.Now.AddMinutes(30), DateTime.Now);
        app.ConfirmEmail(customer.Email, verificationCode);
        check(ReadBool("SELECT EmailVerified FROM Users WHERE Id=$id;", ("$id", customer.Id)), "Email verification consumes the matching token and updates the account");
        Expect<InvalidOperationException>(() => app.ConfirmEmail(customer.Email, verificationCode), "Email verification tokens cannot be replayed");

        int stockBeforeRollback = app.Products("ADO.NET Test Product", includeInactive: true, actor: adminLogin).Single().Stock;
        int ordersBeforeRollback = ReadInt("SELECT COUNT(*) FROM Orders;");
        Expect<InvalidOperationException>(() => app.Checkout(customerLogin, [new CartLine(product, 1), new CartLine(new Product { Id = int.MaxValue, Name = "Missing" }, 1)], customerLogin.Phone, "2 Updated Street", "Cash on delivery"), "Checkout failure after a valid cart line is rejected");
        check(app.Products("ADO.NET Test Product", includeInactive: true, actor: adminLogin).Single().Stock == stockBeforeRollback && ReadInt("SELECT COUNT(*) FROM Orders;") == ordersBeforeRollback, "Failed multi-line checkout rolls back order, stock, and order-item writes");
        Expect<InvalidOperationException>(() => app.Checkout(customerLogin, [new CartLine(product, 1)], customerLogin.Phone, "2 Updated Street", "Bank transfer"), "Unsupported payment type is rejected");
        check(app.Products("ADO.NET Test Product", includeInactive: true, actor: adminLogin).Single().Stock == stockBeforeRollback, "Unsupported payment does not reserve stock");

        var order = app.Checkout(customerLogin, [new CartLine(product, 2)], customerLogin.Phone, "2 Updated Street", "Cash on delivery");
        check(order.Id > 0 && order.Total == 2 * product.Price + 85 && app.OrderItems(order.Id, adminLogin).Single().Quantity == 2, "Checkout commits an order, details, and shipping total");
        check(app.Products("ADO.NET Test Product", includeInactive: true, actor: adminLogin).Single().Stock == stockBeforeRollback - 2, "Checkout reduces stock atomically");
        check(app.OrdersFor(customerLogin).Single().Id == order.Id && app.OrdersFor(adminLogin).Any(x => x.Id == order.Id), "Customer and administrator order history enforce their scopes");
        var persistedOrder = ReadOrder(order.Id);
        check(persistedOrder is not null && persistedOrder.Total == order.Total && app.OrderItems(order.Id, customerLogin).Count == 1, "Committed order and details persist across reopened connections");
        var otherCustomer = app.Register("Other Customer", "other@example.test", "01000000015", "Other123", "");
        Expect<UnauthorizedAccessException>(() => app.OrderItems(order.Id, otherCustomer), "A different customer cannot read another customer's order details");

        bool processingEmailAccepted = await app.UpdateOrderStatusAsync(order.Id, "Processing", adminLogin, new CancellationToken(true));
        check(!processingEmailAccepted && app.OrdersFor(adminLogin).Single(x => x.Id == order.Id).Status == "Processing", "Order status changes commit while unavailable email is reported");
        bool notificationSent = await app.ConfirmOrderAsync(order.Id, adminLogin, new CancellationToken(true));
        check(!notificationSent && app.OrdersFor(adminLogin).Single(x => x.Id == order.Id).Status == "Confirmed" && app.OrdersFor(adminLogin).Single(x => x.Id == order.Id).ConfirmedAt is not null, "Order confirmation commits its timestamp and reports unavailable email");
        check(await app.ConfirmOrderAsync(order.Id, adminLogin), "Repeated order confirmation is idempotent");
        bool cancelSent = await app.UpdateOrderStatusAsync(order.Id, "Cancelled", adminLogin, new CancellationToken(true));
        check(!cancelSent && app.Products("ADO.NET Test Product", includeInactive: true, actor: adminLogin).Single().Stock == stockBeforeRollback, "Cancelling an order restores stock transactionally");
        Expect<InvalidOperationException>(() => app.UpdateOrderStatusAsync(order.Id, "Processing", adminLogin).GetAwaiter().GetResult(), "Cancelled orders cannot be reopened");

        var message = await app.SendMessageAsync(customerLogin, "ADO.NET contact test", "Temporary message body.");
        check(message.Id > 0 && app.Messages(customerLogin, includeAll: false, userId: customer.Id).Single().Id == message.Id, "Customer contact message is inserted and visible to its owner");
        check(app.Messages(adminLogin, search: "contact test").Single().Id == message.Id && app.UnreadMessages(adminLogin) == 1, "Admin inbox search and unread count reflect the message");
        check(app.Messages(adminLogin, status: "New").Single().Id == message.Id && app.Messages(adminLogin, status: "Unanswered").Single().Id == message.Id, "New and unanswered filters return the matching support message");
        app.MarkMessageRead(message.Id, customerLogin);
        check(app.Messages(adminLogin, status: "Read").Single().ReadAt is not null && app.Messages(adminLogin, unreadOnly: true).Count == 0, "Read status and unread filtering persist");
        Expect<UnauthorizedAccessException>(() => app.Messages(customerLogin), "Customer cannot enumerate the administrator message inbox");
        Expect<UnauthorizedAccessException>(() => app.ReplyToMessageAsync(message.Id, "Unauthorized reply", customerLogin).GetAwaiter().GetResult(), "Customer cannot use the administrator message reply operation");
        Expect<InvalidOperationException>(() => app.ReplyToMessageAsync(message.Id, "Test reply", adminLogin, new CancellationToken(true)).GetAwaiter().GetResult(), "Reply reports unavailable local email without changing message status");
        check(app.Messages(adminLogin, status: "Read").Single().Status == "Read", "Failed email reply leaves message status unchanged");

        var banner = new Banner { Title = "Temporary banner", Subtitle = "Test", Active = true };
        app.SaveBanner(banner, adminLogin); banner = app.Banners(actor: adminLogin).Single(x => x.Title == "Temporary banner");
        check(banner.Id > 0 && app.Banners(activeOnly: true).Any(x => x.Id == banner.Id), "Banner create and public active-banner query use SQLite");
        banner.Title = "Updated temporary banner"; app.SaveBanner(banner, adminLogin);
        check(app.Banners(actor: adminLogin).Any(x => x.Id == banner.Id && x.Title == banner.Title), "Banner UPDATE persists");
        app.DeleteBanner(banner.Id, adminLogin);
        check(!app.Banners(actor: adminLogin).Any(x => x.Id == banner.Id), "Banner DELETE removes the selected row");

        app.DeleteProduct(product.Id, adminLogin);
        check(app.Products("ADO.NET Test Product").Count == 0 && app.Products("ADO.NET Test Product", includeInactive: true, actor: adminLogin).Single().Active == false, "Product with order history is safely deactivated instead of losing historical details");
        // The seeded category remains referenced; a clean temporary category exercises safe DELETE.
        var removable = new Category { Name = "Removable test category" }; app.SaveCategory(removable, adminLogin); removable = app.Categories().Single(x => x.Name == removable.Name);
        app.DeleteCategory(removable.Id, adminLogin);
        check(!app.Categories().Any(x => x.Id == removable.Id), "Unreferenced category DELETE persists");

        var managedLogin = app.Login("managed@example.test", "Managed123")!;
        app.ResetUserPassword(managedLogin.Id, "Managed456", adminLogin);
        check(!app.IsAuthenticated(managedLogin) && app.Login("managed@example.test", "Managed456") is not null, "Admin password reset invalidates an old session and stores a replacement hash");
        Expect<UnauthorizedAccessException>(() => app.GetAdminOverview(customerLogin), "Customer session cannot access administrator dashboard metrics");
        await app.RequestPasswordResetAsync(customerLogin.Email, new CancellationToken(true));
        int resetTokenCount = ReadInt("SELECT COUNT(*) FROM SecurityTokens WHERE UserId=$id AND Purpose='PasswordReset';", ("$id", customer.Id));
        await app.RequestPasswordResetAsync(customerLogin.Email, new CancellationToken(true));
        check(resetTokenCount == 1 && ReadInt("SELECT COUNT(*) FROM SecurityTokens WHERE UserId=$id AND Purpose='PasswordReset';", ("$id", customer.Id)) == resetTokenCount, "Password-reset requests are rate-limited when email delivery is unavailable");
        const string resetCode = "integration-password-reset-code";
        InsertToken(customer.Id, "PasswordReset", Hash(resetCode), DateTime.Now.AddMinutes(20), DateTime.Now);
        app.CompletePasswordReset(customerLogin.Email, resetCode, "Customer789");
        check(!app.IsAuthenticated(customerLogin) && app.Login(customerLogin.Email, "Customer789") is not null, "Password reset consumes the code, replaces the password hash, and revokes old sessions");
        app.Logout(customerLogin);
        Expect<UnauthorizedAccessException>(() => app.PrimaryAddress(customerLogin), "Signed-out customer session cannot access account data");

        int auditRows = ReadInt("SELECT COUNT(*) FROM Audit;");
        check(auditRows >= 5, "Administrative mutations write an audit trail in SQLite");
        string injection = "' OR 1=1; DROP TABLE Products; --";
        check(app.Products(injection).Count == 0 && ReadInt("SELECT COUNT(*) FROM Products;") >= 4, "Business search parameters resist SQL injection and leave schema intact");
    }

    private static void ExerciseInitialAdminAtomicity(Action<bool, string> check, string root)
    {
        string path = Path.Combine(root, "atomic.db"); string? previous = Environment.GetEnvironmentVariable("TECHHUB_DATABASE_PATH");
        Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", path);
        try
        {
            SqliteDatabase.Initialize();
            using (var c = SqliteDatabase.OpenConnection())
            {
                using var command = c.CreateCommand(); command.CommandText = "CREATE TRIGGER RejectInitialAdminAudit BEFORE INSERT ON Audit WHEN NEW.Action='InitialAdminCreated' BEGIN SELECT RAISE(ABORT,'injected audit failure'); END;"; command.ExecuteNonQuery();
            }
            bool failed = false; try { new AppService().CreateInitialAdmin("Atomic Admin", "atomic@example.test", "01000000016", "AtomicAdmin123"); } catch (SqliteException) { failed = true; }
            check(failed && ScalarIntAt(path, "SELECT COUNT(*) FROM Users;") == 0 && ScalarIntAt(path, "SELECT COUNT(*) FROM Audit;") == 0, "Initial administrator and audit insert roll back together after a forced database error");
        }
        finally { Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", previous); }
    }

    private static void ExerciseLegacyMigration(Action<bool, string> check, string root)
    {
        string path = Path.Combine(root, "legacy-v1.db"); string? previous = Environment.GetEnvironmentVariable("TECHHUB_DATABASE_PATH");
        Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", path);
        try
        {
            using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString()))
            {
                c.Open(); using var command = c.CreateCommand();
                command.CommandText = """
                    CREATE TABLE TechHubSchema(Version INTEGER NOT NULL); INSERT INTO TechHubSchema VALUES(1);
                    CREATE TABLE Roles(Id INTEGER PRIMARY KEY,Name TEXT NOT NULL); INSERT INTO Roles VALUES(1,'Admin'); INSERT INTO Roles VALUES(2,'Customer');
                    CREATE TABLE Users(Id INTEGER PRIMARY KEY AUTOINCREMENT,FullName TEXT NOT NULL,Email TEXT NOT NULL,Phone TEXT NOT NULL,PasswordHash TEXT NOT NULL,RoleId INTEGER NOT NULL,Active INTEGER NOT NULL);
                    INSERT INTO Users(FullName,Email,Phone,PasswordHash,RoleId,Active) VALUES('Legacy One','legacy@example.test','01000000017','hash',2,1),('Legacy Two','LEGACY@example.test','01000000018','hash',2,1);
                    CREATE TABLE Categories(Id INTEGER PRIMARY KEY AUTOINCREMENT,Name TEXT NOT NULL); INSERT INTO Categories(Name) VALUES('Legacy Category');
                    CREATE TABLE Products(Id INTEGER PRIMARY KEY AUTOINCREMENT,Name TEXT NOT NULL,CategoryId INTEGER NOT NULL,Price TEXT NOT NULL,Stock INTEGER NOT NULL,Description TEXT NOT NULL,Active INTEGER NOT NULL);
                    INSERT INTO Products(Name,CategoryId,Price,Stock,Description,Active) VALUES('Legacy Product',1,'49.50',7,'Keep data',1);
                    CREATE TABLE Orders(Id INTEGER PRIMARY KEY AUTOINCREMENT,Number TEXT NOT NULL,UserId INTEGER,Customer TEXT NOT NULL,Phone TEXT NOT NULL,Email TEXT NOT NULL,Created TEXT NOT NULL,Shipping TEXT NOT NULL,Total TEXT NOT NULL,Status TEXT NOT NULL,Payment TEXT NOT NULL,Address TEXT NOT NULL);
                    INSERT INTO Orders(Number,UserId,Customer,Phone,Email,Created,Shipping,Total,Status,Payment,Address) VALUES('TH-LEGACY-1',1,'Legacy','01000000017','legacy@example.test','2026-01-01','75','124.50','Pending','COD','Legacy address');
                    CREATE TABLE OrderItems(Id INTEGER PRIMARY KEY AUTOINCREMENT,OrderId INTEGER NOT NULL,ProductId INTEGER,Name TEXT NOT NULL,Quantity INTEGER NOT NULL,UnitPrice TEXT NOT NULL);
                    INSERT INTO OrderItems(OrderId,ProductId,Name,Quantity,UnitPrice) VALUES(1,1,'Legacy Product',1,'49.50');
                    CREATE TABLE Settings(Id INTEGER PRIMARY KEY AUTOINCREMENT,ShippingFee TEXT NOT NULL,FreeShippingOver TEXT NOT NULL,LowStockThreshold INTEGER NOT NULL); INSERT INTO Settings(ShippingFee,FreeShippingOver,LowStockThreshold) VALUES('75','1500',4);
                    CREATE TABLE Messages(Id INTEGER PRIMARY KEY AUTOINCREMENT,UserId INTEGER NOT NULL,Created TEXT NOT NULL,Subject TEXT NOT NULL,Body TEXT NOT NULL); INSERT INTO Messages(UserId,Created,Subject,Body) VALUES(1,'2026-01-01','Legacy message','Keep this message');
                    """;
                command.ExecuteNonQuery();
            }
            SqliteDatabase.Initialize();
            check(SqliteDatabase.ReadSchemaVersion() == SqliteDatabase.CurrentSchemaVersion, "Legacy schema copy upgrades through the ADO.NET initializer");
            check(ScalarIntAt(path, "SELECT COUNT(*) FROM Users;") == 2 && ScalarIntAt(path, "SELECT COUNT(*) FROM Products WHERE Name='Legacy Product' AND Stock=7;") == 1, "Migration preserves legacy accounts and product stock");
            check(ScalarIntAt(path, "SELECT COUNT(*) FROM Messages WHERE Body='Keep this message';") == 1 && ScalarDecimalAt(path, "SELECT ShippingFee FROM Settings LIMIT 1;") == 75m, "Migration preserves messages and store settings");
            check(ScalarIntAt(path, "SELECT COUNT(*) FROM OrderItems WHERE Name='Legacy Product';") == 1 && ScalarStringAt(path, "SELECT EmailServiceUrl FROM Settings LIMIT 1;") == "http://127.0.0.1:47831/email", "Migration preserves order details and supplies the local mail endpoint");
            check(Directory.GetFiles(root, "techhub.pre-v2-*.db").Length >= 1, "Legacy database is snapshotted before schema changes");
            bool duplicateRejected = false; using (var c = SqliteDatabase.OpenConnection())
            {
                using var command = c.CreateCommand(); command.CommandText = "INSERT INTO Users(FullName,Email,Phone,PasswordHash,RoleId,Active) VALUES('Duplicate','LEGACY@example.test','01000000019','hash',2,1);";
                try { command.ExecuteNonQuery(); } catch (SqliteException) { duplicateRejected = true; }
            }
            check(duplicateRejected, "Migrated database rejects new case-insensitive duplicate emails while preserving old rows");
        }
        finally { Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", previous); }
    }

    private static void ExerciseOriginalDatabaseSnapshot(Action<bool, string> check, string root, string? configuredPath)
    {
        string source = configuredPath is { Length: > 0 } ? Path.GetFullPath(configuredPath) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TechHub", "techhub.db");
        if (!File.Exists(source)) { Console.WriteLine("NOT TESTED: Original TechHub database snapshot skipped because no source file exists."); return; }
        string copy = Path.Combine(root, "pre-migration-original-copy.db");
        var before = ReadExistingCounts(source);
        byte[] sourceHashBefore = HashDatabaseFile(source);
        SqliteDatabase.CreateSnapshot(source, copy);
        string? previous = Environment.GetEnvironmentVariable("TECHHUB_DATABASE_PATH"); Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", copy);
        try
        {
            SqliteDatabase.Initialize(); var after = ReadExistingCounts(copy);
            check(File.Exists(copy) && before.Users == after.Users && before.Products == after.Products && before.Orders == after.Orders && before.OrderItems == after.OrderItems && before.Messages == after.Messages,
                "A read-only snapshot of the existing database initializes without losing users, products, orders, order items, or messages");
            check(ScalarStringAt(copy, "PRAGMA integrity_check;") == "ok", "The isolated copy of the existing database passes integrity_check");
            check(CryptographicOperations.FixedTimeEquals(sourceHashBefore, HashDatabaseFile(source)), "Schema initialization changes only the separate snapshot; the source database file is byte-for-byte unchanged");
        }
        finally { Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", previous); }
    }

    private static (int Users, int Products, int Orders, int OrderItems, int Messages) ReadExistingCounts(string path)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, ForeignKeys = true }.ToString()); c.Open();
        return (ScalarInt(c, "SELECT COUNT(*) FROM Users;"), ScalarInt(c, "SELECT COUNT(*) FROM Products;"), ScalarInt(c, "SELECT COUNT(*) FROM Orders;"), ScalarInt(c, "SELECT COUNT(*) FROM OrderItems;"), ScalarInt(c, "SELECT COUNT(*) FROM Messages;"));
    }

    private static void ExerciseStartupFailures(Action<bool, string> check, string root)
    {
        string? previous = Environment.GetEnvironmentVariable("TECHHUB_DATABASE_PATH");
        try
        {
            string missing = Path.Combine(root, "startup", "fresh.db"); Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", missing);
            using (var form = new MainForm()) check(!form.DatabaseStartupFailed && form.FirstAdministratorSetupRequired && File.Exists(missing), "Clean startup initializes the file and advances to first-admin setup");
            string directory = Path.Combine(root, "not-a-db-file"); Directory.CreateDirectory(directory); Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", directory);
            using (var form = new MainForm()) check(form.DatabaseStartupFailed, "Unopenable database path produces the startup error state");
            string corrupt = Path.Combine(root, "corrupt.db"); File.WriteAllText(corrupt, "not SQLite"); Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", corrupt);
            using (var form = new MainForm()) check(form.DatabaseStartupFailed, "Corrupt SQLite file produces the startup error state without replacing it");
        }
        finally { Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", previous); }
    }

    private static void ExercisePresentationPreferences(Action<bool, string> check, string root)
    {
        string path = Path.Combine(root, "preferences", "preferences.json"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        foreach (ThemeMode mode in Enum.GetValues<ThemeMode>()) foreach (string language in new[] { "en", "ar" })
        {
            UserPreferences.Save(mode, language, path);
            check(UserPreferences.Load(path) == new UserPreferences(mode, language), $"{language}/{mode} preferences persist and reload");
        }
        File.WriteAllText(path, "{ invalid json"); check(UserPreferences.Load(path) == UserPreferences.Default, "Invalid presentation preferences fall back safely");
        using var rootPanel = new Panel { BackColor = Color.White }; var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight };
        var label = Theme.Label("Sign in"); var input = new TextBox { PlaceholderText = "Email", Text = "test value" }; Localization.RememberPlaceholder(input, "Email"); flow.Controls.Add(label); flow.Controls.Add(input); rootPanel.Controls.Add(flow);
        foreach (ThemeMode mode in Enum.GetValues<ThemeMode>()) foreach (string language in new[] { "en", "ar" })
        {
            Theme.SetMode(mode); Localization.SetLanguage(language); Theme.Apply(rootPanel); Theme.ApplyLocalization(rootPanel);
            check(rootPanel.RightToLeft == (language == "ar" ? RightToLeft.Yes : RightToLeft.No) && flow.FlowDirection == (language == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight), $"{language}/{mode} layout direction is applied");
            check(label.Text == Localization.Translate("Sign in") && input.PlaceholderText == Localization.Translate("Email") && input.Text == "test value", $"{language}/{mode} localization preserves visible input state");
        }
        Theme.SetMode(ThemeMode.Light); Localization.SetLanguage("en");
    }

    private static void InsertToken(int userId, string purpose, string hash, DateTime expires, DateTime created)
    {
        using var c = SqliteDatabase.OpenConnection(); using var command = c.CreateCommand();
        command.CommandText = "INSERT INTO SecurityTokens(UserId,Purpose,TokenHash,ExpiresAt,CreatedAt,UsedAt) VALUES($user,$purpose,$hash,$expires,$created,NULL);";
        command.Parameters.AddWithValue("$user", userId); command.Parameters.AddWithValue("$purpose", purpose); command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$expires", expires.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", System.Globalization.CultureInfo.InvariantCulture)); command.Parameters.AddWithValue("$created", created.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", System.Globalization.CultureInfo.InvariantCulture)); command.ExecuteNonQuery();
    }
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static int ReadInt(string sql, params (string Name, object? Value)[] parameters) => ScalarInt(SqliteDatabase.DatabasePath, sql, parameters);
    private static bool ReadBool(string sql, params (string Name, object? Value)[] parameters) => ReadInt(sql, parameters) != 0;
    private static Order? ReadOrder(int id)
    {
        using var c = SqliteDatabase.OpenConnection(); using var command = c.CreateCommand(); command.CommandText = "SELECT Id,Number,UserId,Customer,Phone,Email,Created,Shipping,Total,Status,Payment,Address,ConfirmedAt FROM Orders WHERE Id=$id;"; command.Parameters.AddWithValue("$id", id);
        using var r = command.ExecuteReader(); if (!r.Read()) return null;
        return new Order { Id = r.GetInt32(0), Number = r.GetString(1), UserId = r.IsDBNull(2) ? null : r.GetInt32(2), Customer = r.GetString(3), Phone = r.GetString(4), Email = r.GetString(5), Created = DateTime.Parse(r.GetString(6)), Shipping = decimal.Parse(r.GetString(7), System.Globalization.CultureInfo.InvariantCulture), Total = decimal.Parse(r.GetString(8), System.Globalization.CultureInfo.InvariantCulture), Status = r.GetString(9), Payment = r.GetString(10), Address = r.GetString(11), ConfirmedAt = r.IsDBNull(12) ? null : DateTime.Parse(r.GetString(12)) };
    }
    private static int ScalarInt(SqliteConnection c, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = c.CreateCommand(); command.CommandText = sql; foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return Convert.ToInt32(command.ExecuteScalar() ?? 0, System.Globalization.CultureInfo.InvariantCulture);
    }
    private static int ScalarInt(string path, string sql, params (string Name, object? Value)[] parameters)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, ForeignKeys = true }.ToString()); c.Open(); return ScalarInt(c, sql, parameters);
    }
    private static decimal ScalarDecimalAt(string path, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString()); c.Open();
        using var command = c.CreateCommand(); command.CommandText = sql; return decimal.Parse(Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!, System.Globalization.CultureInfo.InvariantCulture);
    }
    private static string ScalarString(SqliteConnection c, string sql)
    {
        using var command = c.CreateCommand(); command.CommandText = sql; return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) ?? "";
    }
    private static string ScalarStringAt(string path, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString()); c.Open(); return ScalarString(c, sql);
    }
    private static int ScalarIntAt(string path, string sql) => ScalarInt(path, sql);
    private static bool ContainsMailKeyMarker()
    {
        string solutionRoot = Directory.GetCurrentDirectory();
        if (!File.Exists(Path.Combine(solutionRoot, "MyForm.sln")))
        {
            DirectoryInfo? cursor = new(AppContext.BaseDirectory);
            while (cursor is not null && !File.Exists(Path.Combine(cursor.FullName, "MyForm.sln"))) cursor = cursor.Parent;
            if (cursor is null) return false;
            solutionRoot = cursor.FullName;
        }
        string[] sourceRoots = { Path.Combine(solutionRoot, "MyForm"), Path.Combine(solutionRoot, "TechHub.LocalMailProxy"), Path.Combine(solutionRoot, "TechHub.LocalMailProxy.Security") };
        foreach (string directory in sourceRoots.Where(Directory.Exists))
        foreach (string file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories).Where(x => !x.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase) && !x.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase)))
        {
            string text = File.ReadAllText(file);
            if (text.Contains("xkeys" + "ib-", StringComparison.OrdinalIgnoreCase) || text.Contains("api-" + "key=", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
    private static byte[] HashDatabaseFile(string path)
    {
        // SQLite and database viewers can retain shared native handles.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(file);
    }

    private static void WriteReport(string? outputDirectory, List<string> results)
    {
        if (string.IsNullOrWhiteSpace(outputDirectory)) return;
        Directory.CreateDirectory(outputDirectory); File.WriteAllLines(Path.Combine(outputDirectory, "validation-report.txt"), results);
    }
}
