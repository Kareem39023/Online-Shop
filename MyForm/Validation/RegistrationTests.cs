using Microsoft.Data.Sqlite;
using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;
using MyForm.UserControls;
using System.Diagnostics;

namespace MyForm.Validation;

/// <summary>Service and real WinForms submission checks; all writes use a disposable database.</summary>
internal static class RegistrationTests
{
    internal static void Run(Action<bool, string> check)
    {
        string? previous = Environment.GetEnvironmentVariable("TECHHUB_DATABASE_PATH");
        string directory = Path.Combine(Path.GetTempPath(), "TechHub.Registration." + Guid.NewGuid().ToString("N"));
        string language = Localization.Language;
        ThemeMode theme = Theme.Mode;
        Directory.CreateDirectory(directory);
        Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", Path.Combine(directory, "registration.db"));
        try
        {
            SqliteDatabase.Initialize();
            var service = new AppService();
            foreach (var example in new[]
            {
                ("empty", ""), ("short", "Abc1234"), ("overlong", new string('a', 128) + "1"),
                ("no letter", "12345678"), ("no number", "abcdefgh")
            })
            {
                bool rejected = false;
                try { service.Register("Test Customer", "invalid@example.test", "01000000200", example.Item2, "Address"); }
                catch (FieldValidationException ex) { rejected = ex.Field == "Password" && ex.Message == RegistrationValidationMessages.Password; }
                check(rejected && Count("Users") == 0, "Registration rejects " + example.Item1 + " password with field validation and no database write");
            }
            foreach (string password in new[] { "Abc12345", new string('a', 127) + "1" })
                check(Passwords.Verify(password, Passwords.Hash(password), out _), "Registration accepts password boundary length " + password.Length);

            const string exactPassword = "  ExactPass123  ";
            var customer = service.Register("Test Customer", "  Customer@Example.Test  ", "01000000201", exactPassword, "Test address");
            check(customer.Email == "customer@example.test" && service.PrimaryAddress(customer) == "Test address", "Registration normalizes email casing/outer spaces and persists correctly mapped address");
            string hash;
            using (var c = SqliteDatabase.OpenConnection())
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT PasswordHash FROM Users WHERE Id=$id;";
                cmd.Parameters.AddWithValue("$id", customer.Id);
                hash = (string)cmd.ExecuteScalar()!;
            }
            check(hash.StartsWith("pbkdf2:210000:", StringComparison.Ordinal) && hash != exactPassword && Passwords.Verify(exactPassword, hash, out _) && !Passwords.Verify(exactPassword.Trim(), hash, out _), "Registration stores PBKDF2 only and preserves exact password whitespace");
            check(service.Login(" CUSTOMER@example.TEST ", exactPassword) is not null && service.Login(customer.Email, exactPassword.Trim()) is null, "Registered customer can log in after reopening SQLite with exact password only");
            foreach (string email in new[] { "customer@example.test", "CUSTOMER@EXAMPLE.TEST", "  customer@example.test  " })
            {
                bool rejected = false;
                try { service.Register("Duplicate", email, "01000000202", "ValidPass123", ""); }
                catch (FieldValidationException ex) { rejected = ex.Field == "Email" && ex.Message == RegistrationValidationMessages.DuplicateEmail; }
                check(rejected && Count("Users") == 1, "Duplicate registration is field-specific and creates no account: " + (email.StartsWith(' ') ? "outer spaces" : email.StartsWith('C') ? "different case" : "same email"));
            }
            bool constraintRejected = false;
            try { Execute("INSERT INTO Users(FullName,Email,PasswordHash,RoleId) SELECT FullName,upper(Email),PasswordHash,RoleId FROM Users LIMIT 1;"); }
            catch (SqliteException ex) { constraintRejected = ex.SqliteErrorCode == 19; }
            check(constraintRejected && Count("Users") == 1, "Database uniqueness protection still rejects normalized duplicate writes");

            int successes = 0, duplicates = 0;
            Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            {
                try { new AppService().Register("Concurrent", "concurrent@example.test", "01000000203", "ValidPass123", ""); Interlocked.Increment(ref successes); }
                catch (FieldValidationException ex) when (ex.Field == "Email") { Interlocked.Increment(ref duplicates); }
            }))).GetAwaiter().GetResult();
            check(successes == 1 && duplicates == 1 && Count("Users") == 2, "Two simultaneous registrations of one email create exactly one account and one friendly duplicate error");

            using (var main = new MainForm())
            {
                main.Show();
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                main.ApplyPreferences(ThemeMode.Light, "en", persist: false);
                main.ShowRegister();
                var screen = Find<RegisterControl>(main);
                void Fill(string email, string password)
                {
                    Field(screen, "FullName").Text = "UI Customer";
                    Field(screen, "Email").Text = email;
                    Field(screen, "Phone").Text = "01000000204";
                    Field(screen, "Address").Text = "UI delivery address";
                    Field(screen, "Password").Text = Field(screen, "ConfirmPassword").Text = password;
                }
                void Preserved(string email, string password, string label) => check(!screen.IsDisposed && Field(screen, "FullName").Text == "UI Customer" && Field(screen, "Email").Text == email && Field(screen, "Phone").Text == "01000000204" && Field(screen, "Address").Text == "UI delivery address" && Field(screen, "Password").Text == password && Field(screen, "ConfirmPassword").Text == password, label);
                foreach (string lang in new[] { "en", "ar" })
                {
                    main.ApplyPreferences(lang == "ar" ? ThemeMode.Dark : ThemeMode.Light, lang, persist: false);
                    Fill("ui@example.test", "short");
                    Task pending = screen.SubmitAsync();
                    check(!Find<Button>(screen, "RegistrationSubmit").Enabled && Field(screen, "Email").ReadOnly, "Registration submit/input are locked while processing (" + lang + ")");
                    Pump(screen.SubmitAsync()); // A duplicate submit is ignored while the first one runs.
                    Pump(pending);
                    var error = Find<Label>(screen, "RegistrationPasswordError");
                    string expected = lang == "en" ? RegistrationValidationMessages.Password : "كلمة المرور يجب أن تكون من 8 إلى 128 حرفًا، وتحتوي على حرف واحد ورقم واحد على الأقل.";
                    check(error.Visible && error.Text == expected && error.Parent == Field(screen, "Password").Parent && error.Top >= Field(screen, "Password").Bottom, "Actual WinForms submission displays localized inline password error (" + lang + ")");
                    Preserved("ui@example.test", "short", "All registration inputs survive password validation (" + lang + ")");
                    check(Find<Button>(screen, "RegistrationSubmit").Enabled && !Field(screen, "Password").ReadOnly && Count("Users") == 2, "Validation re-enables retry and duplicate submit does not create users (" + lang + ")");
                    Fill("  CUSTOMER@example.test  ", "ValidPass123");
                    Pump(screen.SubmitAsync());
                    error = Find<Label>(screen, "RegistrationEmailError");
                    expected = lang == "en" ? RegistrationValidationMessages.DuplicateEmail : "هذا البريد الإلكتروني مسجل بالفعل. يمكنك تسجيل الدخول أو استخدام بريد إلكتروني آخر.";
                    check(error.Visible && error.Text == expected && error.Parent == Field(screen, "Email").Parent && !Find<Label>(screen, "RegistrationPasswordError").Visible, "Actual WinForms retry displays localized inline duplicate email and clears stale password error (" + lang + ")");
                    Preserved("  CUSTOMER@example.test  ", "ValidPass123", "All registration inputs survive duplicate email validation (" + lang + ")");
                }
                main.ApplyPreferences(ThemeMode.Light, "en", persist: false);
                check(Find<Label>(screen, "RegistrationEmailError").Text == RegistrationValidationMessages.DuplicateEmail, "Changing form language relocalizes existing validation without recreating inputs");
                Fill("ui@example.test", new string('a', 128) + "1");
                Pump(screen.SubmitAsync());
                check(Field(screen, "Password").Text.Length == 129 && Find<Label>(screen, "RegistrationPasswordError").Visible, "UI preserves an overlong password and reports validation rather than silently truncating it");
                Fill("ui@example.test", "ValidPass123");
                Field(screen, "ConfirmPassword").Text = "Different123";
                Pump(screen.SubmitAsync());
                check(Find<Label>(screen, "RegistrationConfirmPasswordError").Visible && Count("Users") == 2, "Password confirmation mismatch appears inline without an account write");

                Execute("CREATE TRIGGER RegistrationTestFailure BEFORE INSERT ON Addresses BEGIN SELECT RAISE(ABORT,'synthetic private database detail'); END;");
                Fill("ui@example.test", "ValidPass123");
                int addresses = Count("Addresses");
                Pump(screen.SubmitAsync());
                var generic = Find<Label>(screen, "RegistrationFormError");
                check(generic.Visible && generic.Text == RegistrationValidationMessages.GenericFailure && !generic.Text.Contains("synthetic", StringComparison.Ordinal) && main.CurrentUser is null, "Unexpected database error displays generic inline feedback with no stack, private detail, or false success");
                check(Count("Users") == 2 && Count("Addresses") == addresses, "Registration transaction rolls back inserted user when address persistence fails");
                Preserved("ui@example.test", "ValidPass123", "Unexpected database error preserves registration fields for retry");
                Execute("DROP TRIGGER RegistrationTestFailure;");
                // Keep this UI check modal-free; successful customer registration is verified by the service below.
                main.Close();
            }
            var retry = service.Register("UI Customer", "ui@example.test", "01000000204", "ValidPass123", "UI delivery address");
            check(service.Login(retry.Email, "ValidPass123") is not null && Count("Users") == 3, "Successful customer registration persists and logs in after a failed transaction and corrected retry");

            using (var main = new MainForm())
            {
                main.Show();
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                main.ShowSetup();
                var screen = Find<RegisterControl>(main);
                Field(screen, "FullName").Text = "UI Setup Admin";
                Field(screen, "Email").Text = "  Admin@Example.Test  ";
                Field(screen, "Phone").Text = "01000000205";
                Field(screen, "Password").Text = Field(screen, "ConfirmPassword").Text = "  AdminPass123  ";
                Pump(screen.SubmitAsync());
                check(main.CurrentUser?.Email == "admin@example.test" && main.IsAdmin && screen.IsDisposed, "Successful actual WinForms setup commits, signs in as administrator, and navigates only after persistence");
                check(new AppService().Login("ADMIN@example.test", "  AdminPass123  ") is not null, "UI passes the exact password to AppService without field mapping or trimming errors");
                main.Close();
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", previous);
            Theme.SetMode(theme); Localization.SetLanguage(language);
            Directory.Delete(directory, recursive: true);
        }
    }

    private static TextBox Field(Control root, string key) => Find<TextBox>(root, "Registration" + key);
    private static T Find<T>(Control root, string? name = null) where T : Control
    {
        foreach (Control child in root.Controls)
        {
            if (child is T match && (name is null || child.Name == name)) return match;
            try { return Find<T>(child, name); } catch (KeyNotFoundException) { }
        }
        throw new KeyNotFoundException(name ?? typeof(T).Name);
    }
    private static void Pump(Task task)
    {
        var watch = Stopwatch.StartNew();
        var context = SynchronizationContext.Current;
        while (!task.IsCompleted)
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(25)) throw new TimeoutException("Registration UI submission did not complete.");
            Application.DoEvents();
            // DoEvents exits its nested loop and can clear the caller's context. A real
            // Application.Run loop keeps it installed across separate button clicks.
            SynchronizationContext.SetSynchronizationContext(context);
            Thread.Sleep(5);
        }
        task.GetAwaiter().GetResult();
    }
    private static int Count(string table)
    {
        // The table name is selected only from fixed test-owned identifiers above.
        using var c = SqliteDatabase.OpenConnection(); using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM " + table + ";";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }
    private static void Execute(string sql)
    {
        using var c = SqliteDatabase.OpenConnection(); using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
    }
}
