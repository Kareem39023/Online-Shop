using Microsoft.Data.Sqlite;
using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyForm.Validation;

internal static class AdoNetRegressionTests
{
    public static async Task Run(Action<bool, string> check)
    {
        string? previous = Environment.GetEnvironmentVariable("TECHHUB_DATABASE_PATH");
        string directory = Path.Combine(Path.GetTempPath(), "TechHub.AdoNetRegression." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", Path.Combine(directory, "regression.db"));
        try
        {
            SqliteDatabase.Initialize();
            using var handler = new FakeMailHandler();
            using var client = new HttpClient(handler);
            var app = new AppService(client, () => "synthetic-test-token");
            var admin = app.CreateInitialAdmin("Regression Admin", "admin@regression.test", "01000000100", "Admin123");
            var customer = app.Register("Regression Customer", "customer@regression.test", "01000000101", "Customer123", "Test address");
            var outsider = app.Register("Other Customer", "other@regression.test", "01000000102", "Customer123", "Other address");
            int categoryId = app.Categories().First().Id;
            var productInput = new Product { Name = "Regression product %_ العربية", CategoryId = categoryId, Price = 19.95m, Stock = 10, Active = true };
            app.SaveProduct(productInput, admin);
            var product = app.Products("Regression product").Single();
            var order = app.Checkout(customer, [new CartLine(product, 1)], customer.Phone, "Test address", "Cash on delivery");
            await TrackingTests.Run(app, admin, customer, outsider, order, directory, check);
            var message = await app.SendMessageAsync(customer, "Regression support", "Body");

            void Reject<T>(Action action, string label) where T : Exception
            {
                bool denied = false;
                try { action(); } catch (T) { denied = true; }
                check(denied, label);
            }
            void Unauthorized(Action action, string label) => Reject<UnauthorizedAccessException>(action, label);

            var forbidden = new (string Label, Action Action)[]
            {
                ("read private settings", () => app.Settings(customer)),
                ("list users", () => app.Users("", customer)),
                ("list user roles", () => app.UserRoles(customer)),
                ("save a product", () => app.SaveProduct(productInput, customer)),
                ("delete a product", () => app.DeleteProduct(product.Id, customer)),
                ("save a category", () => app.SaveCategory(new Category { Name = "Denied" }, customer)),
                ("delete a category", () => app.DeleteCategory(categoryId, customer)),
                ("read inactive products", () => app.Products(includeInactive: true, actor: customer)),
                ("create users", () => app.SaveUserAsAdmin(0, "Denied", "denied@regression.test", "01000000103", true, true, "Denied123", customer)),
                ("promote a user", () => app.UpdateUserRole(outsider.Id, true, customer)),
                ("reset another user's password", () => app.ResetUserPassword(outsider.Id, "Denied123", customer)),
                ("deactivate users", () => app.ToggleUser(outsider.Id, customer)),
                ("read admin metrics", () => app.GetAdminOverview(customer)),
                ("read low-stock count", () => app.LowStockCount(customer)),
                ("read unread-message count", () => app.UnreadMessages(customer)),
                ("list all banners", () => app.Banners(actor: customer)),
                ("save banners", () => app.SaveBanner(new Banner { Title = "Denied" }, customer)),
                ("delete banners", () => app.DeleteBanner(999, customer)),
                ("upload product images", () => app.SaveProductImage("missing.png", customer)),
                ("upload banner images", () => app.SaveBannerImage("missing.png", customer)),
                ("confirm an order", () => app.ConfirmOrderAsync(order.Id, customer).GetAwaiter().GetResult()),
                ("change order status", () => app.UpdateOrderStatusAsync(order.Id, "Processing", customer).GetAwaiter().GetResult()),
                ("read another customer's messages", () => app.Messages(outsider, includeAll: false, userId: customer.Id)),
                ("mark another customer's message read", () => app.MarkMessageRead(message.Id, outsider)),
                ("request verification for another customer", () => app.RequestEmailVerificationAsync(customer.Id, outsider).GetAwaiter().GetResult())
            };
            foreach (var item in forbidden) Unauthorized(item.Action, "Authorization rejects customer attempting to " + item.Label);
            var forged = new User { Id = admin.Id, RoleId = admin.RoleId, Active = true };
            Unauthorized(() => app.GetAdminOverview(forged), "Forged administrator object cannot establish a service session");
            int originalId = outsider.Id; outsider.Id = admin.Id;
            Unauthorized(() => app.GetAdminOverview(outsider), "Mutating a customer's identifier cannot impersonate an administrator");
            outsider.Id = originalId; outsider.RoleId = admin.RoleId;
            check(!app.IsAdmin(outsider), "Mutating the client role does not change persisted authorization");
            var settings = app.Settings();
            check(settings.SenderEmail == "" && settings.AdministratorEmail == "", "Public settings omit administrative email fields");

            string savedProfileName = customer.FullName;
            Execute("CREATE TRIGGER FailAddressUpdate BEFORE UPDATE OF Text ON Addresses WHEN NEW.Text='rollback profile' BEGIN SELECT RAISE(ABORT,'injected profile address failure'); END;");
            Reject<SqliteException>(() => app.UpdateProfile(customer, "Changed Before Rollback", customer.Email, customer.Phone, null, "rollback profile"), "Injected address failure interrupts profile update after user update");
            Execute("DROP TRIGGER FailAddressUpdate;");
            check(Text("SELECT FullName FROM Users WHERE Id=$id;", ("$id", customer.Id)) == savedProfileName && app.PrimaryAddress(customer) == "Test address", "Failed profile/address update rolls back every changed column");

            check(app.Login(admin.Email, "wrong-password") is null, "Business login rejects invalid credentials");
            check(app.Login("' OR 1=1 --", "Admin123") is null, "Parameterized login resists SQL injection");
            check(app.Products("%").Single().Id == product.Id && app.Products("_").Single().Id == product.Id, "Product search treats SQL wildcard characters literally");
            check(app.Products("REGRESSION PRODUCT %_ العربية").Single().Id == product.Id, "Product search remains case-insensitive");
            check(app.Products("العربية").Single().Id == product.Id, "Parameterized SQLite CRUD preserves Arabic text");
            check(app.OrdersFor(customer, search: order.Number).Single().Id == order.Id && app.OrdersFor(customer, status: "Cancelled").Count == 0, "Order search and status filtering preserve customer ownership");
            check(app.Messages(admin, search: customer.FullName).Single().Id == message.Id, "Support search matches the persisted sender name");
            check(app.Messages(admin, search: customer.Email).Single().Id == message.Id, "Support search matches the persisted sender email");
            int userCount = Count("Users");
            Reject<InvalidOperationException>(() => app.Register("Bad address", "badaddress@regression.test", customer.Phone, "Customer123", new string('a', 501)), "Registration rejects overlong addresses");
            check(Count("Users") == userCount, "Failed registration leaves no partial user row");
            Execute("CREATE TRIGGER FailAddressInsert BEFORE INSERT ON Addresses WHEN NEW.Text='rollback registration' BEGIN SELECT RAISE(ABORT,'injected address failure'); END;");
            Reject<SqliteException>(() => app.Register("Rollback Registration", "rollback@regression.test", "01000000108", "Customer123", "rollback registration"), "Injected address failure interrupts registration after user insert");
            Execute("DROP TRIGGER FailAddressInsert;");
            check(Count("Users") == userCount && Integer("SELECT COUNT(*) FROM Addresses WHERE Text='rollback registration';") == 0, "Failed registration rolls back both the user and address");
            Reject<InvalidOperationException>(() => app.SaveProduct(new Product { Name = "Bad", CategoryId = categoryId, Price = -1, Stock = 1 }, admin), "Service rejects negative product pricing");
            Reject<InvalidOperationException>(() => app.SaveProduct(new Product { Name = "Bad", CategoryId = categoryId, Price = 1, Stock = -1 }, admin), "Service rejects negative product stock");
            Reject<InvalidOperationException>(() => app.SaveProduct(new Product { Id = int.MaxValue, Name = "Missing", CategoryId = categoryId }, admin), "Updating a missing product reports a meaningful error");
            Reject<InvalidOperationException>(() => app.SaveCategory(new Category { Id = int.MaxValue, Name = "Missing" }, admin), "Updating a missing category reports a meaningful error");
            Reject<InvalidOperationException>(() => app.SaveBanner(new Banner { Id = int.MaxValue, Title = "Missing" }, admin), "Updating a missing banner reports a meaningful error");
            Reject<InvalidOperationException>(() => app.SaveSettings(new AppSetting { EmailServiceUrl = "https://external.invalid/email" }, admin), "Settings reject an external mail-service endpoint");
            Reject<InvalidOperationException>(() => app.Checkout(customer, [], customer.Phone, "Test", "Cash on delivery"), "Checkout rejects an empty cart");
            Reject<InvalidOperationException>(() => app.Checkout(customer, [new CartLine(product, 0)], customer.Phone, "Test", "Cash on delivery"), "Checkout rejects zero quantities");
            Reject<InvalidOperationException>(() => app.Checkout(customer, [new CartLine(product, 1000)], customer.Phone, "Test", "Cash on delivery"), "Checkout rejects insufficient stock");
            Reject<InvalidOperationException>(() => app.UpdateOrderStatusAsync(order.Id, "invalid", admin).GetAwaiter().GetResult(), "Order updates reject unknown status values");

            string legacyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("Legacy123")));
            Execute("UPDATE Users SET PasswordHash=$hash WHERE Id=$id;", ("$hash", legacyHash), ("$id", outsider.Id));
            var upgraded = app.Login(outsider.Email, "Legacy123");
            string savedHash = Text("SELECT PasswordHash FROM Users WHERE Id=$id;", ("$id", outsider.Id));
            check(upgraded is not null && savedHash != legacyHash && Passwords.Verify("Legacy123", savedHash, out bool needsUpgrade) && !needsUpgrade, "Business login upgrades a persisted legacy hash through ADO.NET");
            int beforeFailedUserCreate = Count("Users");
            Execute("CREATE TRIGGER FailUserAudit BEFORE INSERT ON Audit WHEN NEW.Action='UserCreated' BEGIN SELECT RAISE(ABORT,'injected user audit failure'); END;");
            Reject<SqliteException>(() => app.SaveUserAsAdmin(0, "Rollback User", "rollbackuser@regression.test", "01000000111", false, true, "Customer123", admin), "Injected audit failure interrupts admin user creation");
            Execute("DROP TRIGGER FailUserAudit;");
            check(Count("Users") == beforeFailedUserCreate && Integer("SELECT COUNT(*) FROM Users WHERE Email='rollbackuser@regression.test';") == 0, "Failed admin user create rolls back the new account");
            var second = app.SaveUserAsAdmin(0, "Second Admin", "second@regression.test", "01000000104", true, true, "Admin456", admin);
            var secondSession = app.Login(second.Email, "Admin456")!;
            var third = app.SaveUserAsAdmin(0, "Third Admin", "third@regression.test", "01000000109", true, true, "Admin789", secondSession);
            var thirdSession = app.Login(third.Email, "Admin789")!;
            Reject<InvalidOperationException>(() => app.UpdateUserRole(secondSession.Id, false, secondSession), "An administrator cannot demote their own account");
            Reject<InvalidOperationException>(() => app.ToggleUser(secondSession.Id, secondSession), "An administrator cannot deactivate their own account");
            app.UpdateUserRole(admin.Id, false, secondSession);
            check(!app.IsAdmin(admin), "A persisted role change immediately revokes a stale admin role");
            Unauthorized(() => app.SaveSettings(new AppSetting(), admin), "A demoted administrator cannot keep using admin services");
            app.ToggleUser(secondSession.Id, thirdSession);
            Reject<InvalidOperationException>(() => app.UpdateUserRole(thirdSession.Id, false, thirdSession), "An administrator cannot demote the only active admin session");
            app.ToggleUser(secondSession.Id, thirdSession);
            app.UpdateUserRole(admin.Id, true, thirdSession);
            app.ToggleUser(customer.Id, thirdSession);
            check(!app.IsAuthenticated(customer) && app.Login(customer.Email, "Customer123") is null, "Persisted deactivation revokes sessions and rejects login");
            app.ToggleUser(customer.Id, thirdSession);
            customer = app.Login(customer.Email, "Customer123")!;
            Reject<InvalidOperationException>(() => app.ToggleUser(secondSession.Id, secondSession), "Administrator self-deactivation is prevented");
            app.Logout(secondSession);
            Unauthorized(() => app.GetAdminOverview(secondSession), "A signed-out administrator cannot reuse their session object");

            // Existing-format timestamps must remain valid: legacy data uses local timestamps without an offset.
            InsertToken(customer.Id, "EmailVerification", "expired-code", DateTime.Now.AddMinutes(-1));
            Reject<InvalidOperationException>(() => app.ConfirmEmail(customer.Email, "expired-code"), "Expired legacy-format verification code is rejected");
            InsertToken(customer.Id, "EmailVerification", "fresh-code", DateTime.Now.AddMinutes(30));
            app.ConfirmEmail(customer.Email, "fresh-code");
            check(Integer("SELECT EmailVerified FROM Users WHERE Id=$id;", ("$id", customer.Id)) == 1, "Unexpired legacy-format verification code remains compatible");
            InsertToken(customer.Id, "PasswordReset", "expired-reset", DateTime.Now.AddMinutes(-1));
            Reject<InvalidOperationException>(() => app.CompletePasswordReset(customer.Email, "expired-reset", "Customer456"), "Expired password reset is rejected");

            // Both network and credentials are replaced by an in-memory handler, never by actual delivery.
            var mailSettings = app.Settings(admin);
            mailSettings.SenderEmail = "sender@regression.test"; mailSettings.AdministratorEmail = "admin@regression.test";
            app.SaveSettings(mailSettings, admin);
            var mail = new EmailNotifications(app, client, () => "synthetic-test-token");
            check(await mail.SendTestAsync("recipient@regression.test"), "Mock email acceptance is reported as successful");
            check(Integer("SELECT COUNT(*) FROM EmailDeliveries WHERE Status='Accepted' AND SentAt IS NOT NULL;") == 1, "Accepted email delivery is persisted through a parameterized INSERT");
            check(Text("SELECT RecipientHash FROM EmailDeliveries LIMIT 1;") == Hash("recipient@regression.test"), "Email delivery stores a recipient hash instead of the email address");
            check(handler.LastRequestAuthenticated, "Email integration retains bearer authentication and idempotency headers");
            handler.StatusCode = HttpStatusCode.BadGateway;
            check(!await mail.SendTestAsync("recipient@regression.test"), "Mock email rejection returns failure");
            check(Integer("SELECT COUNT(*) FROM EmailDeliveries WHERE Status='Failed' AND SentAt IS NULL;") == 1, "Failed email delivery persists with no sent timestamp");
            handler.StatusCode = HttpStatusCode.OK;
            await app.ReplyToMessageAsync(message.Id, "Test reply with ' SQL characters", admin);
            check(app.Messages(admin, status: "Replied").Single().RepliedAt is not null, "Successful mocked support reply persists read/replied timestamps and status");
            check(Integer("SELECT COUNT(*) FROM Audit WHERE Action='SupportReplySent' AND TargetId=$id;", ("$id", message.Id)) == 1, "Successful support reply and its audit record commit together");
            check(await mail.SendOrderPlacedAsync(order), "Order-placement customer and administrator notification paths execute with mock delivery");
            check(await mail.SendOrderAsync(order), "Order receipt notification path executes with mock delivery");
            check(await mail.CheckLocalProxyAsync() && (await mail.ProxyStatusAsync()).Contains("running", StringComparison.Ordinal), "Mail health/status methods use the isolated mock transport");

            var tokenUser = app.Register("Token Customer", "token@regression.test", "01000000105", "Customer123", "Test");
            check(await app.RequestEmailVerificationAsync(tokenUser.Id, tokenUser), "Verification request succeeds with a mocked mail provider");
            string sentCode = handler.LatestCode;
            check(!string.IsNullOrEmpty(sentCode) && Integer("SELECT COUNT(*) FROM SecurityTokens WHERE UserId=$id AND TokenHash=$hash;", ("$id", tokenUser.Id), ("$hash", Hash(sentCode))) == 1, "Verification token is stored hashed and matches only the generated code");
            app.ConfirmEmail(tokenUser.Email, sentCode);
            await app.RequestPasswordResetAsync(tokenUser.Email);
            string resetCode = handler.LatestCode;
            app.CompletePasswordReset(tokenUser.Email, resetCode, "Customer456");
            check(app.Login(tokenUser.Email, "Customer456") is not null, "Complete password-reset request/delivery/consume workflow succeeds with mock mail");
            Reject<InvalidOperationException>(() => app.CompletePasswordReset(tokenUser.Email, resetCode, "Customer789"), "Password-reset token replay is rejected");

            // Trigger failures prove rollback after real INSERT/UPDATE execution, not before the transaction begins.
            int stock = app.Products("Regression product").Single().Stock;
            int orders = Count("Orders"), lines = Count("OrderItems");
            Execute("CREATE TRIGGER FailOrderItem BEFORE INSERT ON OrderItems BEGIN SELECT RAISE(ABORT,'injected order-item failure'); END;");
            Reject<SqliteException>(() => app.Checkout(customer, [new CartLine(product, 1)], customer.Phone, "Failure address", "Cash on delivery"), "Injected order-item database failure interrupts checkout");
            Execute("DROP TRIGGER FailOrderItem;");
            check(Count("Orders") == orders && Count("OrderItems") == lines && app.Products("Regression product").Single().Stock == stock, "SQL failure rolls back order header, stock, and details together");
            Execute("CREATE TRIGGER FailStatusAudit BEFORE INSERT ON Audit WHEN NEW.Action='OrderStatusChanged' BEGIN SELECT RAISE(ABORT,'injected status audit failure'); END;");
            Reject<SqliteException>(() => app.UpdateOrderStatusAsync(order.Id, "Cancelled", admin).GetAwaiter().GetResult(), "Injected audit failure interrupts cancellation");
            Execute("DROP TRIGGER FailStatusAudit;");
            check(app.OrdersFor(admin).Single(x => x.Id == order.Id).Status == "Pending" && app.Products("Regression product").Single().Stock == stock, "Failed cancellation rolls back stock restoration and order status");

            product.Stock = 1; app.SaveProduct(product, admin);
            int beforeConcurrentOrders = Count("Orders");
            var buyerOne = app.Register("Concurrent One", "one@regression.test", "01000000106", "Customer123", "Test");
            var buyerTwo = app.Register("Concurrent Two", "two@regression.test", "01000000107", "Customer123", "Test");
            using var start = new ManualResetEventSlim();
            Task<bool> Buy(User buyer) => Task.Run(() =>
            {
                start.Wait();
                try { app.Checkout(buyer, [new CartLine(product, 1)], buyer.Phone, "Concurrent address", "Cash on delivery"); return true; }
                catch (InvalidOperationException) { return false; }
            });
            var first = Buy(buyerOne); var secondBuy = Buy(buyerTwo); start.Set();
            bool[] bought = await Task.WhenAll(first, secondBuy);
            check(bought.Count(x => x) == 1, "Concurrent checkout permits only one purchase of the final stock unit");
            check(app.Products("Regression product").Single().Stock == 0 && Count("Orders") == beforeConcurrentOrders + 1, "Concurrent checkout never oversells or commits an extra order");
            await app.UpdateOrderStatusAsync(order.Id, "Cancelled", admin);
            int restoredStock = app.Products("Regression product").Single().Stock;
            await app.UpdateOrderStatusAsync(order.Id, "Cancelled", admin);
            check(app.Products("Regression product").Single().Stock == restoredStock, "Repeated cancellation never restores stock twice");
            check(Integer("SELECT COUNT(*) FROM pragma_foreign_key_check;") == 0 && Text("PRAGMA integrity_check;") == "ok", "All regression workflows leave an integral database with no foreign-key violations");

            var reloaded = new AppService(client, () => "synthetic-test-token");
            var reloadedAdmin = reloaded.Login(admin.Email, "Admin123")!;
            check(reloaded.GetAdminOverview(reloadedAdmin).Orders == Count("Orders"), "A new application service reads committed order/report data");
            check(reloaded.Settings(reloadedAdmin).SenderEmail == mailSettings.SenderEmail && reloaded.Messages(reloadedAdmin, status: "Replied").Count == 1, "A new application service reads persisted admin settings and support state");
        }
        finally
        {
            Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", previous);
            try { Directory.Delete(directory, recursive: true); } catch { }
        }
    }

    private sealed class FakeMailHandler : HttpMessageHandler
    {
        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;
        public bool LastRequestAuthenticated { get; private set; }
        public string LatestCode { get; private set; } = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequestAuthenticated = request.Headers.Authorization?.Scheme == "Bearer" && request.Headers.Contains("Idempotency-Key");
            if (request.Content is not null)
            {
                string json = await request.Content.ReadAsStringAsync(cancellationToken);
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.TryGetProperty("htmlContent", out var html))
                {
                    var match = Regex.Match(html.GetString() ?? "", "font-weight:bold[^>]*>([^<]+)</p>");
                    if (match.Success) LatestCode = match.Groups[1].Value;
                }
            }
            return new HttpResponseMessage(StatusCode) { Content = new StringContent("{\"messageId\":\"mock-only\"}") };
        }
    }
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static void InsertToken(int userId, string purpose, string code, DateTime expires) => Execute(
        "INSERT INTO SecurityTokens(UserId,Purpose,TokenHash,ExpiresAt,CreatedAt,UsedAt) VALUES($user,$purpose,$hash,$expires,$created,NULL);",
        ("$user", userId), ("$purpose", purpose), ("$hash", Hash(code)), ("$expires", expires.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)), ("$created", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)));
    private static int Count(string table)
    {
        // Table names are fixed by the callers in this test file, never by application input.
        return Integer($"SELECT COUNT(*) FROM \"{table}\";");
    }
    private static int Integer(string sql, params (string Name, object? Value)[] values) => Convert.ToInt32(Scalar(sql, values), CultureInfo.InvariantCulture);
    private static string Text(string sql, params (string Name, object? Value)[] values) => Convert.ToString(Scalar(sql, values), CultureInfo.InvariantCulture) ?? "";
    private static object? Scalar(string sql, params (string Name, object? Value)[] values)
    {
        using var c = SqliteDatabase.OpenConnection(); using var command = c.CreateCommand(); command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command.ExecuteScalar();
    }
    private static void Execute(string sql, params (string Name, object? Value)[] values)
    {
        using var c = SqliteDatabase.OpenConnection(); using var command = c.CreateCommand(); command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        command.ExecuteNonQuery();
    }
}
