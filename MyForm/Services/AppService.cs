using Microsoft.Data.Sqlite;
using MyForm.Data;
using MyForm.Helpers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace MyForm.Services;

public sealed record CartLine(Product Product, int Quantity);
public sealed record AdminOverview(int ActiveProducts, int ActiveUsers, int Orders, int UnreadMessages, int LowStock, decimal Sales);

/// <summary>Application workflows implemented with explicit, parameterized SQLite ADO.NET commands.</summary>
public sealed partial class AppService
{
    private const string UserColumns = "Id,FullName,Email,Phone,PasswordHash,RoleId,Active,RegisteredAt,EmailVerified";
    private const string ProductColumns = "Id,Name,CategoryId,Price,Stock,Description,Active,coalesce(ImagePath,'')";
    private const string OrderColumns = "Id,Number,UserId,Customer,Phone,Email,Created,Shipping,Total,Status,Payment,Address,ConfirmedAt";
    private const string MessageColumns = "Id,UserId,Created,Subject,Body,SenderName,SenderEmail,Status,ReadAt,RepliedAt";
    private readonly ConditionalWeakTable<User, SessionMarker> sessions = new();
    private readonly HttpClient? testMailClient;
    private readonly Func<string?>? testMailToken;

    public AppService() { }
    internal AppService(HttpClient mailClient, Func<string?> tokenProvider)
    {
        testMailClient = mailClient;
        testMailToken = tokenProvider;
    }
    private EmailNotifications Notifications() => testMailClient is null
        ? new EmailNotifications(this)
        : new EmailNotifications(this, testMailClient, testMailToken!);

    public bool NeedsSetup { get { using var c = SqliteDatabase.OpenConnection(); return !HasActiveAdministrator(c, null); } }
    public bool IsAdmin(User user)
    {
        using var c = SqliteDatabase.OpenConnection();
        try { var persisted = RequireActiveSession(c, null, user); return IsActiveAdmin(c, null, persisted.Id); }
        catch (UnauthorizedAccessException) { return false; }
    }
    public bool IsAuthenticated(User user)
    {
        using var c = SqliteDatabase.OpenConnection();
        try { _ = RequireActiveSession(c, null, user); return true; }
        catch (UnauthorizedAccessException) { return false; }
    }
    public void Logout(User user) => sessions.Remove(user);

    private User RequireActiveSession(SqliteConnection c, SqliteTransaction? tx, User actor)
    {
        if (!sessions.TryGetValue(actor, out var marker) || marker.UserId != actor.Id) throw new UnauthorizedAccessException("Sign in is required for this operation.");
        var persisted = GetUser(c, tx, marker.UserId);
        if (persisted is null || !persisted.Active || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(persisted.PasswordHash), Encoding.UTF8.GetBytes(marker.PasswordHash)))
        {
            sessions.Remove(actor);
            throw new UnauthorizedAccessException("The account session is no longer valid. Sign in again.");
        }
        return persisted;
    }
    private void StartSession(User user)
    {
        string hash = user.PasswordHash;
        sessions.Add(user, new SessionMarker(user.Id, hash));
        user.PasswordHash = "";
    }
    private void RefreshSession(User user, string hash) { if (sessions.TryGetValue(user, out var marker)) marker.PasswordHash = hash; }
    private User RequireAdmin(SqliteConnection c, SqliteTransaction? tx, User actor)
    {
        var persisted = RequireActiveSession(c, tx, actor);
        if (!IsActiveAdmin(c, tx, persisted.Id)) throw new UnauthorizedAccessException("Administrator access is required for this operation.");
        return persisted;
    }
    private sealed class SessionMarker(int userId, string passwordHash) { public int UserId { get; } = userId; public string PasswordHash { get; set; } = passwordHash; }

    private static bool IsActiveAdmin(SqliteConnection c, SqliteTransaction? tx, int id) => ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM Users u JOIN Roles r ON r.Id=u.RoleId WHERE u.Id=$id AND u.Active=1 AND lower(r.Name)='admin');", ("$id", id)) != 0;
    private static bool HasActiveAdministrator(SqliteConnection c, SqliteTransaction? tx) => ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM Users u JOIN Roles r ON r.Id=u.RoleId WHERE u.Active=1 AND lower(r.Name)='admin');") != 0;
    private static int RoleId(SqliteConnection c, SqliteTransaction? tx, string role) => ScalarInt(c, tx, "SELECT Id FROM Roles WHERE lower(Name)=lower($name) ORDER BY Id LIMIT 1;", ("$name", role));
    private static bool EmailExists(SqliteConnection c, SqliteTransaction? tx, string email, int exceptId = 0) =>
        ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM Users WHERE Id<>$except AND lower(trim(Email))=lower(trim($email)));", ("$except", exceptId), ("$email", email)) != 0;

    public User? Login(string email, string password)
    {
        if (password is null || password.Length > 128 || string.IsNullOrWhiteSpace(email)) return null;
        using var c = SqliteDatabase.OpenConnection();
        string normalized = email.Trim().ToLowerInvariant();
        var user = QuerySingle(c, null, $"SELECT {UserColumns} FROM Users WHERE lower(trim(Email))=$email AND Active=1 LIMIT 1;", ReadUser, ("$email", normalized));
        if (user is null || !Passwords.Verify(password, user.PasswordHash, out bool upgrade)) return null;
        if (upgrade)
        {
            string hash = Passwords.Hash(password);
            if (Execute(c, null, "UPDATE Users SET PasswordHash=$hash WHERE Id=$id AND PasswordHash=$old;", ("$hash", hash), ("$id", user.Id), ("$old", user.PasswordHash)) != 1) return null;
            user.PasswordHash = hash;
        }
        StartSession(user);
        return user;
    }

    public User CreateInitialAdmin(string name, string email, string phone, string password)
    {
        string fullName = RegistrationField("FullName", () => Bounded(name, "Name", 160)), normalized = RegistrationField("Email", () => ValidEmail(email)), phoneNumber = RegistrationField("Phone", () => ValidPhone(phone)), hash = Passwords.Hash(password);
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction();
        int role = RoleId(c, tx, "Admin");
        if (role <= 0) throw new InvalidOperationException("The administrator role is missing from the database.");
        if (HasActiveAdministrator(c, tx)) throw new InvalidOperationException("An active administrator account already exists.");
        if (EmailExists(c, tx, normalized)) throw new FieldValidationException("Email", RegistrationValidationMessages.DuplicateEmail);
        var user = new User { FullName = fullName, Email = normalized, Phone = phoneNumber, PasswordHash = hash, RoleId = role, Active = true, RegisteredAt = DateTime.Now, EmailVerified = false };
        user.Id = (int)Insert(c, tx, "INSERT INTO Users(FullName,Email,Phone,PasswordHash,RoleId,Active,RegisteredAt,EmailVerified) VALUES($name,$email,$phone,$hash,$role,1,$registered,0) RETURNING Id;", ("$name", user.FullName), ("$email", user.Email), ("$phone", user.Phone), ("$hash", hash), ("$role", role), ("$registered", DateValue(user.RegisteredAt)));
        AddAudit(c, tx, user.Id, "InitialAdminCreated", "User", user.Id);
        tx.Commit(); StartSession(user); return user;
    }

    public User Register(string name, string email, string phone, string password, string address)
    {
        string fullName = RegistrationField("FullName", () => Bounded(name, "Name", 160)), normalized = RegistrationField("Email", () => ValidEmail(email)), phoneNumber = RegistrationField("Phone", () => ValidPhone(phone)), hash = Passwords.Hash(password);
        string? deliveryAddress = string.IsNullOrWhiteSpace(address) ? null : RegistrationField("Address", () => Bounded(address, "Delivery address", 500));
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction();
        int role = RoleId(c, tx, "Customer");
        if (role <= 0) throw new InvalidOperationException("The customer role is missing from the database.");
        if (EmailExists(c, tx, normalized)) throw new FieldValidationException("Email", RegistrationValidationMessages.DuplicateEmail);
        var user = new User { FullName = fullName, Email = normalized, Phone = phoneNumber, PasswordHash = hash, RoleId = role, Active = true, RegisteredAt = DateTime.Now, EmailVerified = false };
        try
        {
            user.Id = (int)Insert(c, tx, "INSERT INTO Users(FullName,Email,Phone,PasswordHash,RoleId,Active,RegisteredAt,EmailVerified) VALUES($name,$email,$phone,$hash,$role,1,$registered,0) RETURNING Id;", ("$name", user.FullName), ("$email", user.Email), ("$phone", user.Phone), ("$hash", hash), ("$role", role), ("$registered", DateValue(user.RegisteredAt)));
        }
        catch (SqliteException ex) when (IsEmailUniquenessViolation(ex))
        {
            throw new FieldValidationException("Email", RegistrationValidationMessages.DuplicateEmail);
        }
        if (deliveryAddress is not null) Execute(c, tx, "INSERT INTO Addresses(UserId,Text) VALUES($user,$text);", ("$user", user.Id), ("$text", deliveryAddress));
        tx.Commit(); StartSession(user); return user;
    }

    private static bool IsEmailUniquenessViolation(SqliteException exception) =>
        exception.SqliteErrorCode == 19 && (exception.SqliteExtendedErrorCode is 2067 or 1811) &&
        (exception.Message.Contains("Users.Email", StringComparison.OrdinalIgnoreCase) ||
         exception.Message.Contains("IX_Users_Email_Normalized", StringComparison.OrdinalIgnoreCase));

    private static T RegistrationField<T>(string field, Func<T> validate)
    {
        try { return validate(); }
        catch (InvalidOperationException ex) { throw new FieldValidationException(field, ex.Message); }
    }

    public async Task<bool> RequestEmailVerificationAsync(int userId, User actor, CancellationToken token = default)
    {
        using var c = SqliteDatabase.OpenConnection(); var persisted = RequireActiveSession(c, null, actor);
        if (persisted.Id != userId && !IsActiveAdmin(c, null, persisted.Id)) throw new UnauthorizedAccessException("You can only verify your own email address.");
        var user = QuerySingle(c, null, $"SELECT {UserColumns} FROM Users WHERE Id=$id AND Active=1;", ReadUser, ("$id", userId)) ?? throw new InvalidOperationException("Account not found.");
        if (user.EmailVerified) return true;
        return await CreateAndSendVerificationCodeAsync(user, token).ConfigureAwait(false);
    }
    public async Task RequestEmailVerificationForAddressAsync(string email, CancellationToken token = default)
    {
        string normalized; try { normalized = ValidEmail(email); } catch (InvalidOperationException) { return; }
        User? user; using (var c = SqliteDatabase.OpenConnection()) user = QuerySingle(c, null, $"SELECT {UserColumns} FROM Users WHERE Active=1 AND lower(trim(Email))=$email LIMIT 1;", ReadUser, ("$email", normalized));
        if (user is null || user.EmailVerified) return;
        _ = await CreateAndSendVerificationCodeAsync(user, token).ConfigureAwait(false);
    }
    private async Task<bool> CreateAndSendVerificationCodeAsync(User user, CancellationToken token)
    {
        const string purpose = "EmailVerification"; DateTime now = DateTime.Now; string code = NewSecureCode(), hash = HashToken(code); long id;
        using (var c = SqliteDatabase.OpenConnection()) using (var tx = c.BeginTransaction())
        {
            if (TokenRateLimited(c, tx, user.Id, purpose, now)) return false;
            id = Insert(c, tx, "INSERT INTO SecurityTokens(UserId,Purpose,TokenHash,ExpiresAt,CreatedAt,UsedAt) VALUES($user,$purpose,$hash,$expires,$created,NULL) RETURNING Id;", ("$user", user.Id), ("$purpose", purpose), ("$hash", hash), ("$expires", DateValue(now.AddMinutes(30))), ("$created", DateValue(now)));
            tx.Commit();
        }
        bool sent = await Notifications().SendVerificationCodeAsync(user.Email, user.FullName, code, "verify:" + user.Id + ":" + hash, token).ConfigureAwait(false);
        if (!sent) using (var c = SqliteDatabase.OpenConnection()) Execute(c, null, "UPDATE SecurityTokens SET UsedAt=$used WHERE Id=$id;", ("$used", DateValue(DateTime.Now)), ("$id", id));
        return sent;
    }
    public void ConfirmEmail(string email, string code)
    {
        string normalized = ValidEmail(email); if (string.IsNullOrWhiteSpace(code)) throw new InvalidOperationException("The verification code is invalid or expired.");
        string supplied = HashToken(code.Trim()); using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction();
        var user = QuerySingle(c, tx, $"SELECT {UserColumns} FROM Users WHERE lower(trim(Email))=$email AND Active=1 LIMIT 1;", ReadUser, ("$email", normalized)) ?? throw new InvalidOperationException("The verification code is invalid or expired.");
        var records = QueryList(c, tx, "SELECT Id,TokenHash FROM SecurityTokens WHERE UserId=$user AND Purpose='EmailVerification' AND UsedAt IS NULL AND datetime(ExpiresAt)>datetime($now) ORDER BY datetime(CreatedAt) DESC LIMIT 5;", r => (Id: Int32(r, 0), Hash: r.GetString(1)), ("$user", user.Id), ("$now", DateValue(DateTime.Now)));
        var match = records.FirstOrDefault(x => FixedHashEquals(x.Hash, supplied)); if (match.Id == 0) throw new InvalidOperationException("The verification code is invalid or expired.");
        string now = DateValue(DateTime.Now); Execute(c, tx, "UPDATE Users SET EmailVerified=1 WHERE Id=$id;", ("$id", user.Id));
        foreach (var record in records) Execute(c, tx, "UPDATE SecurityTokens SET UsedAt=$used WHERE Id=$id;", ("$used", now), ("$id", record.Id));
        tx.Commit();
    }

    public void UpdateProfile(User current, string name, string email, string phone, string? newPassword, string? address = null)
    {
        string fullName = Bounded(name, "Name", 160), emailAddress = ValidEmail(email), phoneNumber = ValidPhone(phone);
        if (!string.IsNullOrWhiteSpace(newPassword)) Passwords.Validate(newPassword);
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); var user = RequireActiveSession(c, tx, current);
        if (EmailExists(c, tx, emailAddress, user.Id)) throw new InvalidOperationException("This email is already registered.");
        bool changedEmail = !user.Email.Equals(emailAddress, StringComparison.OrdinalIgnoreCase);
        user.FullName = fullName; user.Email = emailAddress; user.Phone = phoneNumber; if (changedEmail) user.EmailVerified = false;
        if (!string.IsNullOrWhiteSpace(newPassword)) user.PasswordHash = Passwords.Hash(newPassword);
        Execute(c, tx, "UPDATE Users SET FullName=$name,Email=$email,Phone=$phone,EmailVerified=$verified,PasswordHash=$hash WHERE Id=$id;", ("$name", user.FullName), ("$email", user.Email), ("$phone", user.Phone), ("$verified", user.EmailVerified), ("$hash", user.PasswordHash), ("$id", user.Id));
        if (address is not null)
        {
            var rows = QueryList(c, tx, "SELECT Id,Text FROM Addresses WHERE UserId=$user ORDER BY Id;", r => (Id: Int32(r, 0), Text: r.GetString(1)), ("$user", user.Id));
            if (string.IsNullOrWhiteSpace(address)) Execute(c, tx, "DELETE FROM Addresses WHERE UserId=$user;", ("$user", user.Id));
            else
            {
                string text = Bounded(address, "Delivery address", 500);
                if (rows.Count == 0) Execute(c, tx, "INSERT INTO Addresses(UserId,Text) VALUES($user,$text);", ("$user", user.Id), ("$text", text));
                else { Execute(c, tx, "UPDATE Addresses SET Text=$text WHERE Id=$id;", ("$text", text), ("$id", rows[0].Id)); foreach (var duplicate in rows.Skip(1)) Execute(c, tx, "DELETE FROM Addresses WHERE Id=$id;", ("$id", duplicate.Id)); }
            }
        }
        tx.Commit(); current.FullName = user.FullName; current.Email = user.Email; current.Phone = user.Phone; current.EmailVerified = user.EmailVerified;
        if (!string.IsNullOrWhiteSpace(newPassword)) RefreshSession(current, user.PasswordHash);
    }
    public string PrimaryAddress(User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); var user = RequireActiveSession(c, null, actor);
        return ScalarString(c, null, "SELECT Text FROM Addresses WHERE UserId=$user ORDER BY Id LIMIT 1;", ("$user", user.Id)) ?? "";
    }

    public async Task RequestPasswordResetAsync(string email, CancellationToken token = default)
    {
        string normalized; try { normalized = ValidEmail(email); } catch (InvalidOperationException) { return; }
        User? user; using (var c = SqliteDatabase.OpenConnection()) user = QuerySingle(c, null, $"SELECT {UserColumns} FROM Users WHERE lower(trim(Email))=$email AND Active=1 LIMIT 1;", ReadUser, ("$email", normalized));
        if (user is null) return;
        DateTime now = DateTime.Now; string code = NewSecureCode(), hash = HashToken(code); long id;
        using (var c = SqliteDatabase.OpenConnection()) using (var tx = c.BeginTransaction())
        {
            if (TokenRateLimited(c, tx, user.Id, "PasswordReset", now)) return;
            id = Insert(c, tx, "INSERT INTO SecurityTokens(UserId,Purpose,TokenHash,ExpiresAt,CreatedAt,UsedAt) VALUES($user,'PasswordReset',$hash,$expires,$created,NULL) RETURNING Id;", ("$user", user.Id), ("$hash", hash), ("$expires", DateValue(now.AddMinutes(20))), ("$created", DateValue(now)));
            tx.Commit();
        }
        bool sent = await Notifications().SendResetCodeAsync(user.Email, user.FullName, code, "password-reset:" + user.Id + ":" + hash, token).ConfigureAwait(false);
        if (!sent) using (var c = SqliteDatabase.OpenConnection()) Execute(c, null, "UPDATE SecurityTokens SET UsedAt=$used WHERE Id=$id;", ("$used", DateValue(DateTime.Now)), ("$id", id));
    }
    private static bool TokenRateLimited(SqliteConnection c, SqliteTransaction? tx, int userId, string purpose, DateTime now)
    {
        int count = ScalarInt(c, tx, "SELECT COUNT(*) FROM SecurityTokens WHERE UserId=$user AND Purpose=$purpose AND datetime(CreatedAt)>=datetime($since);", ("$user", userId), ("$purpose", purpose), ("$since", DateValue(now.AddHours(-1))));
        string? latest = ScalarString(c, tx, "SELECT CreatedAt FROM SecurityTokens WHERE UserId=$user AND Purpose=$purpose ORDER BY datetime(CreatedAt) DESC LIMIT 1;", ("$user", userId), ("$purpose", purpose));
        DateTime? latestLocal = latest is null ? null : DateTime.Parse(latest, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        if (latestLocal?.Kind == DateTimeKind.Utc) latestLocal = latestLocal.Value.ToLocalTime();
        return count >= 5 || latestLocal >= now.AddMinutes(-1);
    }
    public void CompletePasswordReset(string email, string code, string newPassword)
    {
        Passwords.Validate(newPassword); string normalized = ValidEmail(email);
        if (string.IsNullOrWhiteSpace(code)) throw new InvalidOperationException("The reset code is invalid or expired.");
        string supplied = HashToken(code.Trim()); using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction();
        var user = QuerySingle(c, tx, $"SELECT {UserColumns} FROM Users WHERE lower(trim(Email))=$email AND Active=1 LIMIT 1;", ReadUser, ("$email", normalized)) ?? throw new InvalidOperationException("The reset code is invalid or expired.");
        var records = QueryList(c, tx, "SELECT Id,TokenHash FROM SecurityTokens WHERE UserId=$user AND Purpose='PasswordReset' AND UsedAt IS NULL AND datetime(ExpiresAt)>datetime($now) ORDER BY datetime(CreatedAt) DESC LIMIT 5;", r => (Id: Int32(r, 0), Hash: r.GetString(1)), ("$user", user.Id), ("$now", DateValue(DateTime.Now)));
        var match = records.FirstOrDefault(x => FixedHashEquals(x.Hash, supplied)); if (match.Id == 0) throw new InvalidOperationException("The reset code is invalid or expired.");
        Execute(c, tx, "UPDATE Users SET PasswordHash=$hash WHERE Id=$id;", ("$hash", Passwords.Hash(newPassword)), ("$id", user.Id));
        foreach (var record in records) Execute(c, tx, "UPDATE SecurityTokens SET UsedAt=$used WHERE Id=$id;", ("$used", DateValue(DateTime.Now)), ("$id", record.Id));
        tx.Commit();
    }

    public async Task<bool> ConfirmOrderAsync(int orderId, User actor, CancellationToken token = default)
    {
        Order order;
        using (var c = SqliteDatabase.OpenConnection()) using (var tx = c.BeginTransaction())
        {
            RequireAdmin(c, tx, actor); order = QuerySingle(c, tx, $"SELECT {OrderColumns} FROM Orders WHERE Id=$id;", ReadOrder, ("$id", orderId)) ?? throw new InvalidOperationException("Order not found.");
            if (order.Status == "Cancelled") throw new InvalidOperationException("A cancelled order cannot be confirmed.");
            if (order.Status == "Confirmed") return true;
            order.Status = "Confirmed"; order.ConfirmedAt = DateTime.Now;
            Execute(c, tx, "UPDATE Orders SET Status='Confirmed',ConfirmedAt=$confirmed WHERE Id=$id;", ("$confirmed", DateValue(order.ConfirmedAt.Value)), ("$id", orderId));
            AddAudit(c, tx, actor.Id, "OrderConfirmed", "Order", orderId); tx.Commit();
        }
        return await Notifications().SendOrderConfirmationAsync(order, token).ConfigureAwait(false);
    }

    public List<Product> Products(string search = "", int? categoryId = null, bool includeInactive = false, User? actor = null)
    {
        using var c = SqliteDatabase.OpenConnection();
        if (includeInactive) RequireAdmin(c, null, actor ?? throw new UnauthorizedAccessException("Administrator access is required for this operation."));
        search = BoundedOptional(search, "Search", 120);
        return QueryList(c, null, $"SELECT {ProductColumns} FROM Products WHERE ($inactive=1 OR Active=1) AND ($category IS NULL OR $category<=0 OR CategoryId=$category) AND ($search='' OR instr(lower(Name),lower($search))>0 OR instr(lower(Description),lower($search))>0) ORDER BY Name COLLATE NOCASE;", ReadProduct, ("$inactive", includeInactive), ("$category", categoryId), ("$search", search));
    }
    public List<Category> Categories()
    {
        using var c = SqliteDatabase.OpenConnection(); return QueryList(c, null, "SELECT Id,Name,coalesce(ImagePath,'') FROM Categories ORDER BY Name COLLATE NOCASE;", ReadCategory);
    }
    public void SaveProduct(Product input, User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); RequireAdmin(c, tx, actor);
        if (input.Price < 0 || input.Price > 1_000_000 || input.Stock < 0 || input.Stock > 1_000_000) throw new InvalidOperationException("Price and stock must be between zero and 1,000,000.");
        if (input.CategoryId <= 0 || ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM Categories WHERE Id=$id);", ("$id", input.CategoryId)) == 0) throw new InvalidOperationException("Choose an existing product category.");
        string name = Bounded(input.Name, "Product name", 160), description = BoundedOptional(input.Description, "Product description", 2000), image = SafeStoredImagePath(input.ImagePath);
        decimal price = decimal.Round(input.Price, 2);
        if (input.Id == 0) Execute(c, tx, "INSERT INTO Products(Name,CategoryId,Price,Stock,Description,Active,ImagePath) VALUES($name,$category,$price,$stock,$description,$active,$image);", ("$name", name), ("$category", input.CategoryId), ("$price", price), ("$stock", input.Stock), ("$description", description), ("$active", input.Active), ("$image", image));
        else if (Execute(c, tx, "UPDATE Products SET Name=$name,CategoryId=$category,Price=$price,Stock=$stock,Description=$description,Active=$active,ImagePath=$image WHERE Id=$id;", ("$name", name), ("$category", input.CategoryId), ("$price", price), ("$stock", input.Stock), ("$description", description), ("$active", input.Active), ("$image", image), ("$id", input.Id)) == 0) throw new InvalidOperationException("Product not found.");
        tx.Commit();
    }
    public void SaveCategory(Category input, User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); RequireAdmin(c, tx, actor);
        string name = Bounded(input.Name, "Category name", 100);
        if (ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM Categories WHERE Id<>$id AND lower(trim(Name))=lower(trim($name)));", ("$id", input.Id), ("$name", name)) != 0) throw new InvalidOperationException("A category with this name already exists.");
        string image = SafeStoredImagePath(input.ImagePath);
        if (input.Id == 0) Execute(c, tx, "INSERT INTO Categories(Name,ImagePath) VALUES($name,$image);", ("$name", name), ("$image", image));
        else if (Execute(c, tx, "UPDATE Categories SET Name=$name,ImagePath=$image WHERE Id=$id;", ("$name", name), ("$image", image), ("$id", input.Id)) == 0) throw new InvalidOperationException("Category not found.");
        tx.Commit();
    }
    public void DeleteCategory(int categoryId, User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); RequireAdmin(c, tx, actor);
        if (ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM Categories WHERE Id=$id);", ("$id", categoryId)) == 0) return;
        if (ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM Products WHERE CategoryId=$id);", ("$id", categoryId)) != 0) throw new InvalidOperationException("Move or remove this category's products before deleting the category.");
        Execute(c, tx, "DELETE FROM Categories WHERE Id=$id;", ("$id", categoryId)); tx.Commit();
    }
    public void DeleteProduct(int id, User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); RequireAdmin(c, tx, actor);
        if (ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM Products WHERE Id=$id);", ("$id", id)) == 0) return;
        if (ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM OrderItems WHERE ProductId=$id);", ("$id", id)) != 0) Execute(c, tx, "UPDATE Products SET Active=0 WHERE Id=$id;", ("$id", id));
        else Execute(c, tx, "DELETE FROM Products WHERE Id=$id;", ("$id", id));
        tx.Commit();
    }

    public Order Checkout(User user, IReadOnlyCollection<CartLine> cart, string phone, string address, string payment)
    {
        if (cart.Count == 0) throw new InvalidOperationException("Your cart is empty.");
        if (cart.Count > 100 || cart.Any(x => x.Quantity < 1 || x.Quantity > 1000)) throw new InvalidOperationException("Cart quantities are invalid.");
        string phoneNumber = ValidPhone(phone), deliveryAddress = Bounded(address, "Delivery address", 500);
        if (payment != "Cash on delivery") throw new InvalidOperationException("Cash on delivery is the currently available payment method.");
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction();
        var persisted = RequireActiveSession(c, tx, user);
        var settings = QuerySingle(c, tx, "SELECT Id,ShippingFee,FreeShippingOver,LowStockThreshold,SenderName,SenderEmail,AdministratorEmail,EmailServiceUrl FROM Settings ORDER BY Id LIMIT 1;", ReadSetting) ?? new AppSetting();
        var order = new Order { Number = "TH-" + DateTime.Now.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture) + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), UserId = persisted.Id, Customer = persisted.FullName, Email = persisted.Email, Phone = phoneNumber, Address = deliveryAddress, Payment = payment, Created = DateTime.Now, Status = "Pending" };
        order.Id = (int)Insert(c, tx, "INSERT INTO Orders(Number,UserId,Customer,Phone,Email,Created,Shipping,Total,Status,Payment,Address,ConfirmedAt) VALUES($number,$user,$customer,$phone,$email,$created,0,0,$status,$payment,$address,NULL) RETURNING Id;", ("$number", order.Number), ("$user", persisted.Id), ("$customer", order.Customer), ("$phone", order.Phone), ("$email", order.Email), ("$created", DateValue(order.Created)), ("$status", order.Status), ("$payment", order.Payment), ("$address", order.Address));
        foreach (var line in cart)
        {
            var product = QuerySingle(c, tx, $"SELECT {ProductColumns} FROM Products WHERE Id=$id AND Active=1;", ReadProduct, ("$id", line.Product.Id)) ?? throw new InvalidOperationException($"{line.Product.Name} is unavailable.");
            if (product.Stock < line.Quantity || Execute(c, tx, "UPDATE Products SET Stock=Stock-$quantity WHERE Id=$id AND Active=1 AND Stock >= $quantity;", ("$quantity", line.Quantity), ("$id", product.Id)) != 1) throw new InvalidOperationException($"Not enough stock for {product.Name}.");
            order.Total += product.Price * line.Quantity;
            Execute(c, tx, "INSERT INTO OrderItems(OrderId,ProductId,Name,Quantity,UnitPrice) VALUES($order,$product,$name,$quantity,$price);", ("$order", order.Id), ("$product", product.Id), ("$name", product.Name), ("$quantity", line.Quantity), ("$price", product.Price));
        }
        order.Shipping = order.Total >= settings.FreeShippingOver ? 0 : settings.ShippingFee; order.Total += order.Shipping;
        Execute(c, tx, "UPDATE Orders SET Shipping=$shipping,Total=$total WHERE Id=$id;", ("$shipping", order.Shipping), ("$total", order.Total), ("$id", order.Id));
        if (ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM Addresses WHERE UserId=$user AND Text=$text);", ("$user", persisted.Id), ("$text", deliveryAddress)) == 0) Execute(c, tx, "INSERT INTO Addresses(UserId,Text) VALUES($user,$text);", ("$user", persisted.Id), ("$text", deliveryAddress));
        tx.Commit(); return order;
    }
    public List<Order> OrdersFor(User user, string search = "", string? status = null)
    {
        search = BoundedOptional(search, "Search", 120); using var c = SqliteDatabase.OpenConnection(); var persisted = RequireActiveSession(c, null, user);
        bool admin = IsActiveAdmin(c, null, persisted.Id); string? selectedStatus = string.IsNullOrWhiteSpace(status) || status == "All statuses" ? null : status;
        return QueryList(c, null, $"SELECT {OrderColumns} FROM Orders WHERE ($admin=1 OR UserId=$user) AND ($search='' OR instr(lower(Number),lower($search))>0 OR instr(lower(Customer),lower($search))>0 OR instr(lower(Email),lower($search))>0) AND ($status IS NULL OR Status=$status) ORDER BY datetime(Created) DESC LIMIT 300;", ReadOrder, ("$admin", admin), ("$user", persisted.Id), ("$search", search), ("$status", selectedStatus));
    }
    public List<OrderItem> OrderItems(int orderId, User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); var persisted = RequireActiveSession(c, null, actor);
        var order = QuerySingle(c, null, $"SELECT {OrderColumns} FROM Orders WHERE Id=$id;", ReadOrder, ("$id", orderId)) ?? throw new InvalidOperationException("Order not found.");
        if (!IsActiveAdmin(c, null, persisted.Id) && order.UserId != persisted.Id) throw new UnauthorizedAccessException("You cannot view this order.");
        return QueryList(c, null, "SELECT Id,OrderId,ProductId,Name,Quantity,UnitPrice FROM OrderItems WHERE OrderId=$order ORDER BY Id;", ReadOrderItem, ("$order", orderId));
    }
    public async Task<bool> UpdateOrderStatusAsync(int id, string status, User actor, CancellationToken token = default)
    {
        if (status is not ("Pending" or "Confirmed" or "Processing" or "Shipped" or "Completed" or "Cancelled")) throw new InvalidOperationException("Choose a valid order status.");
        Order order;
        using (var c = SqliteDatabase.OpenConnection()) using (var tx = c.BeginTransaction())
        {
            RequireAdmin(c, tx, actor); order = QuerySingle(c, tx, $"SELECT {OrderColumns} FROM Orders WHERE Id=$id;", ReadOrder, ("$id", id)) ?? throw new InvalidOperationException("Order not found.");
            if (order.Status == "Cancelled" && status != "Cancelled") throw new InvalidOperationException("A cancelled order cannot be reopened; place a new order instead.");
            if (order.Status == "Completed" && status != "Completed") throw new InvalidOperationException("Completed orders cannot be changed.");
            if (status == "Cancelled" && order.Status is "Shipped" or "Completed") throw new InvalidOperationException("An order cannot be cancelled after it has shipped.");
            if (order.Status == status) return true;
            if (status == "Cancelled" && order.Status != "Cancelled")
            {
                var items = QueryList(c, tx, "SELECT ProductId,Quantity FROM OrderItems WHERE OrderId=$id;", r => (ProductId: r.IsDBNull(0) ? 0 : Int32(r, 0), Quantity: Int32(r, 1)), ("$id", id));
                foreach (var item in items) if (item.ProductId > 0) Execute(c, tx, "UPDATE Products SET Stock=Stock+$quantity WHERE Id=$id;", ("$quantity", item.Quantity), ("$id", item.ProductId));
            }
            DateTime? confirmed = order.ConfirmedAt; if (status == "Confirmed" && confirmed is null) confirmed = DateTime.Now;
            Execute(c, tx, "UPDATE Orders SET Status=$status,ConfirmedAt=$confirmed WHERE Id=$id;", ("$status", status), ("$confirmed", confirmed is null ? null : DateValue(confirmed.Value)), ("$id", id));
            AddAudit(c, tx, actor.Id, "OrderStatusChanged", "Order", id); tx.Commit(); order.Status = status; order.ConfirmedAt = confirmed;
        }
        var mail = Notifications();
        return status == "Confirmed" ? await mail.SendOrderConfirmationAsync(order, token).ConfigureAwait(false) : await mail.SendOrderStatusAsync(order, token).ConfigureAwait(false);
    }

    public List<User> Users(string search, User actor)
    {
        search = BoundedOptional(search, "Search", 120); using var c = SqliteDatabase.OpenConnection(); RequireAdmin(c, null, actor);
        return QueryList(c, null, "SELECT Id,FullName,Email,Phone,'' AS PasswordHash,RoleId,Active,RegisteredAt,EmailVerified FROM Users WHERE ($search='' OR instr(lower(FullName),lower($search))>0 OR instr(lower(Email),lower($search))>0) ORDER BY FullName COLLATE NOCASE LIMIT 300;", ReadUser, ("$search", search));
    }
    public Dictionary<int, string> UserRoles(User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); RequireAdmin(c, null, actor);
        return QueryList(c, null, "SELECT Id,Name FROM Roles ORDER BY Id;", r => (Id: Int32(r, 0), Name: r.GetString(1))).ToDictionary(x => x.Id, x => x.Name);
    }
    public string RoleName(int roleId)
    {
        using var c = SqliteDatabase.OpenConnection(); return ScalarString(c, null, "SELECT Name FROM Roles WHERE Id=$id;", ("$id", roleId)) ?? "Customer";
    }
    public void UpdateUserRole(int userId, bool admin, User actor)
    {
        if (userId == actor.Id) throw new InvalidOperationException("Use My account to manage your own profile; your role cannot be changed here.");
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); RequireAdmin(c, tx, actor);
        var user = GetUser(c, tx, userId) ?? throw new InvalidOperationException("User not found.");
        int adminRole = RoleId(c, tx, "Admin"), customerRole = RoleId(c, tx, "Customer"); EnsureAnotherAdminIfRemoving(c, tx, user, admin, user.Active, adminRole);
        Execute(c, tx, "UPDATE Users SET RoleId=$role WHERE Id=$id;", ("$role", admin ? adminRole : customerRole), ("$id", userId));
        AddAudit(c, tx, actor.Id, admin ? "UserPromoted" : "UserDemoted", "User", userId); tx.Commit();
    }
    public User SaveUserAsAdmin(int id, string name, string email, string phone, bool admin, bool active, string? password, User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); RequireAdmin(c, tx, actor);
        if (id != 0 && id == actor.Id) throw new InvalidOperationException("Use My account to edit your own profile or password.");
        string fullName = Bounded(name, "Name", 160), normalized = ValidEmail(email), phoneNumber = ValidPhone(phone);
        if (EmailExists(c, tx, normalized, id)) throw new InvalidOperationException("This email is already registered.");
        int adminRole = RoleId(c, tx, "Admin"), customerRole = RoleId(c, tx, "Customer"); bool isNew = id == 0;
        User? user = isNew ? null : GetUser(c, tx, id) ?? throw new InvalidOperationException("User not found.");
        if (isNew && string.IsNullOrWhiteSpace(password)) throw new InvalidOperationException("Set an initial password for the new account.");
        if (user is not null && user.Id == actor.Id && (admin != (user.RoleId == adminRole) || active != user.Active)) throw new InvalidOperationException("Use My account to edit your own profile; your access cannot be changed here.");
        if (user is not null) EnsureAnotherAdminIfRemoving(c, tx, user, admin, active, adminRole);
        DateTime registered = user?.RegisteredAt ?? DateTime.Now; bool verified = user?.EmailVerified ?? false;
        if (user is not null && !user.Email.Equals(normalized, StringComparison.OrdinalIgnoreCase)) verified = false;
        string hash = user?.PasswordHash ?? ""; if (!string.IsNullOrWhiteSpace(password)) hash = Passwords.Hash(password);
        int role = admin ? adminRole : customerRole;
        if (isNew) id = (int)Insert(c, tx, "INSERT INTO Users(FullName,Email,Phone,PasswordHash,RoleId,Active,RegisteredAt,EmailVerified) VALUES($name,$email,$phone,$hash,$role,$active,$registered,$verified) RETURNING Id;", ("$name", fullName), ("$email", normalized), ("$phone", phoneNumber), ("$hash", hash), ("$role", role), ("$active", active), ("$registered", DateValue(registered)), ("$verified", verified));
        else Execute(c, tx, "UPDATE Users SET FullName=$name,Email=$email,Phone=$phone,PasswordHash=$hash,RoleId=$role,Active=$active,EmailVerified=$verified WHERE Id=$id;", ("$name", fullName), ("$email", normalized), ("$phone", phoneNumber), ("$hash", hash), ("$role", role), ("$active", active), ("$verified", verified), ("$id", id));
        AddAudit(c, tx, actor.Id, isNew ? "UserCreated" : "UserUpdated", "User", id); tx.Commit();
        return new User { Id = id, FullName = fullName, Email = normalized, Phone = phoneNumber, RoleId = role, Active = active, RegisteredAt = registered, EmailVerified = verified };
    }
    private static void EnsureAnotherAdminIfRemoving(SqliteConnection c, SqliteTransaction tx, User user, bool admin, bool active, int adminRole)
    {
        if (user.Active && user.RoleId == adminRole && (!admin || !active) && ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM Users WHERE Id<>$id AND Active=1 AND RoleId=$role);", ("$id", user.Id), ("$role", adminRole)) == 0)
            throw new InvalidOperationException("At least one active administrator must remain.");
    }
    public void ResetUserPassword(int userId, string password, User actor)
    {
        if (userId == actor.Id) throw new InvalidOperationException("Use My account to change your own password."); Passwords.Validate(password);
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); RequireAdmin(c, tx, actor);
        if (GetUser(c, tx, userId) is null) throw new InvalidOperationException("User not found.");
        Execute(c, tx, "UPDATE Users SET PasswordHash=$hash WHERE Id=$id;", ("$hash", Passwords.Hash(password)), ("$id", userId));
        Execute(c, tx, "UPDATE SecurityTokens SET UsedAt=$used WHERE UserId=$id AND Purpose='PasswordReset' AND UsedAt IS NULL;", ("$used", DateValue(DateTime.Now)), ("$id", userId));
        AddAudit(c, tx, actor.Id, "AdminPasswordReset", "User", userId); tx.Commit();
    }
    public void ToggleUser(int id, User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); RequireAdmin(c, tx, actor);
        var user = GetUser(c, tx, id) ?? throw new InvalidOperationException("User not found.");
        if (user.Id == actor.Id) throw new InvalidOperationException("You cannot deactivate your own account.");
        int adminRole = RoleId(c, tx, "Admin");
        if (user.Active && user.RoleId == adminRole && ScalarInt(c, tx, "SELECT EXISTS(SELECT 1 FROM Users WHERE Id<>$id AND Active=1 AND RoleId=$role);", ("$id", id), ("$role", adminRole)) == 0) throw new InvalidOperationException("At least one active administrator must remain.");
        bool active = !user.Active; Execute(c, tx, "UPDATE Users SET Active=$active WHERE Id=$id;", ("$active", active), ("$id", id));
        AddAudit(c, tx, actor.Id, active ? "UserActivated" : "UserDeactivated", "User", id); tx.Commit();
    }

    public List<CustomerMessage> Messages(User actor, bool includeAll = true, int userId = 0, string search = "", string? status = null, bool unreadOnly = false)
    {
        search = BoundedOptional(search, "Search", 120); using var c = SqliteDatabase.OpenConnection(); var persisted = RequireActiveSession(c, null, actor);
        if (includeAll) RequireAdmin(c, null, actor); else if (userId != persisted.Id && !IsActiveAdmin(c, null, persisted.Id)) throw new UnauthorizedAccessException("You cannot view these messages.");
        string userFilter = includeAll ? "1=1" : "UserId=$user";
        string statusFilter = status switch { "New" => "Status='New'", "Read" => "Status='Read'", "Replied" => "Status='Replied'", "Unanswered" => "RepliedAt IS NULL", _ => "1=1" };
        string sql = $"SELECT {MessageColumns} FROM Messages WHERE {userFilter} AND ($search='' OR instr(lower(Subject),lower($search))>0 OR instr(lower(SenderName),lower($search))>0 OR instr(lower(SenderEmail),lower($search))>0 OR instr(lower(Body),lower($search))>0) AND ($unread=0 OR ReadAt IS NULL) AND {statusFilter} ORDER BY datetime(Created) DESC LIMIT 300;";
        return QueryList(c, null, sql, ReadMessage, ("$user", userId), ("$search", search), ("$unread", unreadOnly));
    }
    public async Task<CustomerMessage> SendMessageAsync(User user, string subject, string body, CancellationToken token = default)
    {
        using var c = SqliteDatabase.OpenConnection(); var persisted = RequireActiveSession(c, null, user);
        var message = new CustomerMessage { UserId = persisted.Id, Created = DateTime.Now, Subject = Bounded(subject, "Subject", 180), Body = Bounded(body, "Message", 4000), SenderName = persisted.FullName, SenderEmail = persisted.Email, Status = "New" };
        message.Id = (int)Insert(c, null, "INSERT INTO Messages(UserId,Created,Subject,Body,SenderName,SenderEmail,Status,ReadAt,RepliedAt) VALUES($user,$created,$subject,$body,$name,$email,'New',NULL,NULL) RETURNING Id;", ("$user", message.UserId), ("$created", DateValue(message.Created)), ("$subject", message.Subject), ("$body", message.Body), ("$name", message.SenderName), ("$email", message.SenderEmail));
        string? admin = ScalarString(c, null, "SELECT AdministratorEmail FROM Settings ORDER BY Id LIMIT 1;");
        if (!string.IsNullOrWhiteSpace(admin)) _ = await Notifications().SendSupportNotificationAsync(message, admin, token).ConfigureAwait(false);
        return message;
    }
    public void MarkMessageRead(int id, User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); var persisted = RequireActiveSession(c, tx, actor);
        var message = QuerySingle(c, tx, $"SELECT {MessageColumns} FROM Messages WHERE Id=$id;", ReadMessage, ("$id", id)); if (message is null) return;
        if (message.UserId != persisted.Id && !IsActiveAdmin(c, tx, persisted.Id)) throw new UnauthorizedAccessException("You cannot update this message.");
        Execute(c, tx, "UPDATE Messages SET ReadAt=coalesce(ReadAt,$now),Status=CASE WHEN Status='New' THEN 'Read' ELSE Status END WHERE Id=$id;", ("$now", DateValue(DateTime.Now)), ("$id", id)); tx.Commit();
    }
    public AppSetting Settings(User? actor = null)
    {
        using var c = SqliteDatabase.OpenConnection(); var setting = QuerySingle(c, null, "SELECT Id,ShippingFee,FreeShippingOver,LowStockThreshold,SenderName,SenderEmail,AdministratorEmail,EmailServiceUrl FROM Settings ORDER BY Id LIMIT 1;", ReadSetting) ?? new AppSetting();
        if (actor is not null) { RequireAdmin(c, null, actor); return setting; }
        return new AppSetting { ShippingFee = setting.ShippingFee, FreeShippingOver = setting.FreeShippingOver };
    }
    internal AppSetting MailSettings()
    {
        using var c = SqliteDatabase.OpenConnection(); return QuerySingle(c, null, "SELECT Id,ShippingFee,FreeShippingOver,LowStockThreshold,SenderName,SenderEmail,AdministratorEmail,EmailServiceUrl FROM Settings ORDER BY Id LIMIT 1;", ReadSetting) ?? new AppSetting();
    }
    public void SaveSettings(AppSetting input, User actor)
    {
        if (input.ShippingFee < 0 || input.ShippingFee > 100_000 || input.FreeShippingOver < 0 || input.FreeShippingOver > 1_000_000 || input.LowStockThreshold < 0 || input.LowStockThreshold > 100_000) throw new InvalidOperationException("Shipping and stock settings are outside their allowed ranges.");
        string admin = string.IsNullOrWhiteSpace(input.AdministratorEmail) ? "" : ValidEmail(input.AdministratorEmail), sender = Bounded(input.SenderName, "Sender name", 120), senderEmail = string.IsNullOrWhiteSpace(input.SenderEmail) ? "" : ValidEmail(input.SenderEmail);
        if (!Uri.TryCreate(input.EmailServiceUrl?.Trim(), UriKind.Absolute, out var endpoint) || endpoint.Scheme != "http" || endpoint.Host != "127.0.0.1" || endpoint.Port != 47831 || endpoint.AbsolutePath != "/email") throw new InvalidOperationException("Email service must use the local address http://127.0.0.1:47831/email.");
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); RequireAdmin(c, tx, actor);
        int id = ScalarInt(c, tx, "SELECT Id FROM Settings ORDER BY Id LIMIT 1;");
        if (id == 0) id = (int)Insert(c, tx, "INSERT INTO Settings(ShippingFee,FreeShippingOver,LowStockThreshold,SenderName,SenderEmail,AdministratorEmail,EmailServiceUrl) VALUES($fee,$free,$threshold,$name,$sender,$admin,$url) RETURNING Id;", ("$fee", input.ShippingFee), ("$free", input.FreeShippingOver), ("$threshold", input.LowStockThreshold), ("$name", sender), ("$sender", senderEmail), ("$admin", admin), ("$url", endpoint.ToString()));
        else Execute(c, tx, "UPDATE Settings SET ShippingFee=$fee,FreeShippingOver=$free,LowStockThreshold=$threshold,SenderName=$name,SenderEmail=$sender,AdministratorEmail=$admin,EmailServiceUrl=$url WHERE Id=$id;", ("$fee", input.ShippingFee), ("$free", input.FreeShippingOver), ("$threshold", input.LowStockThreshold), ("$name", sender), ("$sender", senderEmail), ("$admin", admin), ("$url", endpoint.ToString()), ("$id", id));
        AddAudit(c, tx, actor.Id, "SettingsChanged", "Settings", id); tx.Commit();
    }
    private static int ReadLowStockThreshold(SqliteConnection c, SqliteTransaction? tx) => ScalarInt(c, tx, "SELECT LowStockThreshold FROM Settings ORDER BY Id LIMIT 1;", 5);
    public int LowStockCount(User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); RequireAdmin(c, null, actor); return ScalarInt(c, null, "SELECT COUNT(*) FROM Products WHERE Active=1 AND Stock<=$threshold;", ("$threshold", ReadLowStockThreshold(c, null)));
    }
    public int UnreadMessages(User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); RequireAdmin(c, null, actor); return ScalarInt(c, null, "SELECT COUNT(*) FROM Messages WHERE ReadAt IS NULL;");
    }
    public AdminOverview GetAdminOverview(User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); RequireAdmin(c, null, actor); int threshold = ReadLowStockThreshold(c, null);
        int products = ScalarInt(c, null, "SELECT COUNT(*) FROM Products WHERE Active=1;"), users = ScalarInt(c, null, "SELECT COUNT(*) FROM Users WHERE Active=1;"), orders = ScalarInt(c, null, "SELECT COUNT(*) FROM Orders;"), unread = ScalarInt(c, null, "SELECT COUNT(*) FROM Messages WHERE ReadAt IS NULL;"), low = ScalarInt(c, null, "SELECT COUNT(*) FROM Products WHERE Active=1 AND Stock<=$threshold;", ("$threshold", threshold));
        decimal sales = QueryList(c, null, "SELECT Total FROM Orders WHERE Status<>'Cancelled';", r => DecimalValue(r, 0)).Sum();
        return new AdminOverview(products, users, orders, unread, low, sales);
    }
    public List<Banner> Banners(bool activeOnly = false, User? actor = null)
    {
        using var c = SqliteDatabase.OpenConnection(); if (!activeOnly) RequireAdmin(c, null, actor ?? throw new UnauthorizedAccessException("Administrator access is required for this operation."));
        return QueryList(c, null, "SELECT Id,Title,Subtitle,coalesce(ImagePath,''),Active FROM Banners WHERE ($active=0 OR Active=1) ORDER BY Id;", ReadBanner, ("$active", activeOnly));
    }
    public void SaveBanner(Banner input, User actor)
    {
        string title = Bounded(input.Title, "Banner title", 160), subtitle = BoundedOptional(input.Subtitle, "Banner subtitle", 300), image = SafeStoredImagePath(input.ImagePath);
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); RequireAdmin(c, tx, actor); int id = input.Id;
        if (id == 0) id = (int)Insert(c, tx, "INSERT INTO Banners(Title,Subtitle,ImagePath,Active) VALUES($title,$subtitle,$image,$active) RETURNING Id;", ("$title", title), ("$subtitle", subtitle), ("$image", image), ("$active", input.Active));
        else if (Execute(c, tx, "UPDATE Banners SET Title=$title,Subtitle=$subtitle,ImagePath=$image,Active=$active WHERE Id=$id;", ("$title", title), ("$subtitle", subtitle), ("$image", image), ("$active", input.Active), ("$id", id)) == 0) throw new InvalidOperationException("Banner not found.");
        AddAudit(c, tx, actor.Id, input.Id == 0 ? "BannerCreated" : "BannerUpdated", "Banner", id); tx.Commit();
    }
    public void DeleteBanner(int id, User actor)
    {
        using var c = SqliteDatabase.OpenConnection(); using var tx = c.BeginTransaction(); RequireAdmin(c, tx, actor);
        if (Execute(c, tx, "DELETE FROM Banners WHERE Id=$id;", ("$id", id)) == 0) return;
        AddAudit(c, tx, actor.Id, "BannerDeleted", "Banner", id); tx.Commit();
    }
    public async Task ReplyToMessageAsync(int messageId, string reply, User actor, CancellationToken token = default)
    {
        string response = Bounded(reply, "Reply", 4000); CustomerMessage message;
        using (var c = SqliteDatabase.OpenConnection()) { RequireAdmin(c, null, actor); message = QuerySingle(c, null, $"SELECT {MessageColumns} FROM Messages WHERE Id=$id;", ReadMessage, ("$id", messageId)) ?? throw new InvalidOperationException("Message not found."); }
        var mail = Notifications();
        if (!await mail.SendReplyAsync(message, response, token).ConfigureAwait(false)) throw new InvalidOperationException("The reply was not sent. Check the local mail proxy and sender settings, then try again.");
        using var db = SqliteDatabase.OpenConnection(); using var tx = db.BeginTransaction(); RequireAdmin(db, tx, actor);
        Execute(db, tx, "UPDATE Messages SET Status='Replied',ReadAt=coalesce(ReadAt,$now),RepliedAt=$now WHERE Id=$id;", ("$now", DateValue(DateTime.Now)), ("$id", messageId));
        AddAudit(db, tx, actor.Id, "SupportReplySent", "Message", messageId); tx.Commit();
    }
    public string SaveProductImage(string sourceFile, User actor)
    {
        using (var c = SqliteDatabase.OpenConnection()) RequireAdmin(c, null, actor);
        string ext = Path.GetExtension(sourceFile).ToLowerInvariant(); if (ext is not (".jpg" or ".jpeg" or ".png")) throw new InvalidOperationException("Choose a JPG or PNG image.");
        ImageStorage.ValidateUpload(sourceFile); string directory = Path.Combine(SqliteDatabase.DataDirectory, "Images", "Products"); Directory.CreateDirectory(directory);
        string name = Guid.NewGuid().ToString("N") + ext; File.Copy(sourceFile, Path.Combine(directory, name)); return Path.Combine("Images", "Products", name);
    }
    public string SaveBannerImage(string sourceFile, User actor)
    {
        using (var c = SqliteDatabase.OpenConnection()) RequireAdmin(c, null, actor);
        string ext = Path.GetExtension(sourceFile).ToLowerInvariant(); if (ext is not (".jpg" or ".jpeg" or ".png")) throw new InvalidOperationException("Choose a JPG or PNG image.");
        ImageStorage.ValidateUpload(sourceFile); string directory = Path.Combine(SqliteDatabase.DataDirectory, "Images", "Banners"); Directory.CreateDirectory(directory);
        string name = Guid.NewGuid().ToString("N") + ext; File.Copy(sourceFile, Path.Combine(directory, name)); return Path.Combine("Images", "Banners", name);
    }

    private static string Required(string? value, string label) => string.IsNullOrWhiteSpace(value) ? throw new InvalidOperationException($"{label} is required.") : value.Trim();
    private static string Bounded(string? value, string label, int max)
    {
        string text = Required(value, label); if (text.Length > max) throw new InvalidOperationException($"{label} must be {max} characters or fewer."); return text;
    }
    private static string BoundedOptional(string? value, string label, int max)
    {
        string text = value?.Trim() ?? ""; if (text.Length > max) throw new InvalidOperationException($"{label} must be {max} characters or fewer."); return text;
    }
    private static string SafeStoredImagePath(string? path)
    {
        string text = path?.Trim() ?? ""; if (text.Length == 0) return "";
        if (Path.IsPathRooted(text) || text.Contains("..", StringComparison.Ordinal)) throw new InvalidOperationException("Image paths must refer to the TechHub image store.");
        return text.Replace('\\', '/');
    }
    private static string ValidPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) throw new InvalidOperationException("Enter an Egyptian mobile number, such as 01012345678.");
        if (phone.Any(c => !char.IsDigit(c) && !char.IsWhiteSpace(c) && c is not ('+' or '(' or ')' or '-'))) throw new InvalidOperationException("Enter an Egyptian mobile number, such as 01012345678.");
        string digits = new(phone.Where(char.IsDigit).ToArray());
        if (digits.StartsWith("0020", StringComparison.Ordinal)) digits = digits[4..]; else if (digits.StartsWith("20", StringComparison.Ordinal) && digits.Length == 12) digits = digits[2..];
        if (digits.Length != 11 || !digits.StartsWith("01", StringComparison.Ordinal) || digits[2] is not ('0' or '1' or '2' or '5')) throw new InvalidOperationException("Enter an Egyptian mobile number, such as 01012345678.");
        return digits;
    }
    private static string ValidEmail(string email)
    {
        string value = Bounded(email, "Email", 320).Trim().ToLowerInvariant();
        try { var parsed = new System.Net.Mail.MailAddress(value); if (!parsed.Address.Equals(value, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Enter a valid email address."); }
        catch (FormatException) { throw new InvalidOperationException("Enter a valid email address."); }
        return value;
    }
    private static string NewSecureCode() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string HashToken(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static bool FixedHashEquals(string left, string right)
    {
        try { return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(left), Convert.FromHexString(right)); } catch (FormatException) { return false; }
    }
    // Retain the local DateTime storage format used by the existing SQLite data.
    private static string DateValue(DateTime value) => value.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);

    private static User? GetUser(SqliteConnection c, SqliteTransaction? tx, int id) => QuerySingle(c, tx, $"SELECT {UserColumns} FROM Users WHERE Id=$id;", ReadUser, ("$id", id));
    private static void AddAudit(SqliteConnection c, SqliteTransaction? tx, int actor, string action, string type, int target) => Execute(c, tx, "INSERT INTO Audit(ActorUserId,Action,TargetType,TargetId,CreatedAt) VALUES($actor,$action,$type,$target,$created);", ("$actor", actor), ("$action", action), ("$type", type), ("$target", target), ("$created", DateValue(DateTime.Now)));
    private static SqliteCommand Command(SqliteConnection c, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = c.CreateCommand(); command.Transaction = tx; command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }
    private static int Execute(SqliteConnection c, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(c, tx, sql, parameters); return command.ExecuteNonQuery();
    }
    private static long Insert(SqliteConnection c, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(c, tx, sql, parameters); return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
    private static int ScalarInt(SqliteConnection c, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(c, tx, sql, parameters); return Convert.ToInt32(command.ExecuteScalar() ?? 0, CultureInfo.InvariantCulture);
    }
    private static int ScalarInt(SqliteConnection c, SqliteTransaction? tx, string sql, int defaultValue, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(c, tx, sql, parameters); object? value = command.ExecuteScalar(); return value is null or DBNull ? defaultValue : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }
    private static string? ScalarString(SqliteConnection c, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(c, tx, sql, parameters); object? value = command.ExecuteScalar(); return value is null or DBNull ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }
    private static T? QuerySingle<T>(SqliteConnection c, SqliteTransaction? tx, string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(c, tx, sql, parameters); using var reader = command.ExecuteReader(); return reader.Read() ? map(reader) : default;
    }
    private static List<T> QueryList<T>(SqliteConnection c, SqliteTransaction? tx, string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] parameters)
    {
        var list = new List<T>(); using var command = Command(c, tx, sql, parameters); using var reader = command.ExecuteReader(); while (reader.Read()) list.Add(map(reader)); return list;
    }
    private static int Int32(SqliteDataReader r, int i) => Convert.ToInt32(r.GetValue(i), CultureInfo.InvariantCulture);
    private static bool Boolean(SqliteDataReader r, int i) => Int32(r, i) != 0;
    private static decimal DecimalValue(SqliteDataReader r, int i) => decimal.Parse(Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)!, NumberStyles.Number, CultureInfo.InvariantCulture);
    private static DateTime DateTimeValue(SqliteDataReader r, int i) => DateTime.Parse(Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind | DateTimeStyles.AllowWhiteSpaces);
    private static DateTime? NullableDateTime(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : DateTimeValue(r, i);
    private static User ReadUser(SqliteDataReader r) => new() { Id = Int32(r, 0), FullName = r.GetString(1), Email = r.GetString(2), Phone = r.GetString(3), PasswordHash = r.GetString(4), RoleId = Int32(r, 5), Active = Boolean(r, 6), RegisteredAt = DateTimeValue(r, 7), EmailVerified = Boolean(r, 8) };
    private static Product ReadProduct(SqliteDataReader r) => new() { Id = Int32(r, 0), Name = r.GetString(1), CategoryId = Int32(r, 2), Price = DecimalValue(r, 3), Stock = Int32(r, 4), Description = r.GetString(5), Active = Boolean(r, 6), ImagePath = r.GetString(7) };
    private static Category ReadCategory(SqliteDataReader r) => new() { Id = Int32(r, 0), Name = r.GetString(1), ImagePath = r.GetString(2) };
    private static Order ReadOrder(SqliteDataReader r) => new() { Id = Int32(r, 0), Number = r.GetString(1), UserId = r.IsDBNull(2) ? null : Int32(r, 2), Customer = r.GetString(3), Phone = r.GetString(4), Email = r.GetString(5), Created = DateTimeValue(r, 6), Shipping = DecimalValue(r, 7), Total = DecimalValue(r, 8), Status = r.GetString(9), Payment = r.GetString(10), Address = r.GetString(11), ConfirmedAt = NullableDateTime(r, 12) };
    private static OrderItem ReadOrderItem(SqliteDataReader r) => new() { Id = Int32(r, 0), OrderId = Int32(r, 1), ProductId = r.IsDBNull(2) ? null : Int32(r, 2), Name = r.GetString(3), Quantity = Int32(r, 4), UnitPrice = DecimalValue(r, 5) };
    private static AppSetting ReadSetting(SqliteDataReader r) => new() { Id = Int32(r, 0), ShippingFee = DecimalValue(r, 1), FreeShippingOver = DecimalValue(r, 2), LowStockThreshold = Int32(r, 3), SenderName = r.GetString(4), SenderEmail = r.GetString(5), AdministratorEmail = r.GetString(6), EmailServiceUrl = r.GetString(7) };
    private static CustomerMessage ReadMessage(SqliteDataReader r) => new() { Id = Int32(r, 0), UserId = Int32(r, 1), Created = DateTimeValue(r, 2), Subject = r.GetString(3), Body = r.GetString(4), SenderName = r.GetString(5), SenderEmail = r.GetString(6), Status = r.GetString(7), ReadAt = NullableDateTime(r, 8), RepliedAt = NullableDateTime(r, 9) };
    private static Banner ReadBanner(SqliteDataReader r) => new() { Id = Int32(r, 0), Title = r.GetString(1), Subtitle = r.GetString(2), ImagePath = r.GetString(3), Active = Boolean(r, 4) };
}
