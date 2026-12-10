using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;
using MyForm.UserControls;

namespace MyForm;

public sealed class MainForm : Form
{
    private readonly Panel sidebar = new();
    private readonly Panel pageHost = new();
    private TableLayoutPanel? shellLayout;
    private readonly FlowLayoutPanel nav = new();
    private readonly Label identity = new();
    private readonly Button themeToggle = new();
    private readonly Button languageToggle = new();
    private readonly bool isAdminPreview;
    private readonly HashSet<Task> activities = new();
    private bool finishingActivities;
    public AppService Service { get; } = new();
    public User? CurrentUser { get; private set; }
    internal bool DatabaseStartupFailed { get; private set; }
    internal bool FirstAdministratorSetupRequired { get; private set; }
    public bool IsAdmin => CurrentUser is not null && Service.IsAdmin(CurrentUser);

    public MainForm()
    {
        UserPreferences preferences = UserPreferences.Load();
        Theme.SetMode(preferences.Theme);
        Localization.SetLanguage(preferences.Language);
        bool demoDatabase = SqliteDatabase.DatabasePath.Contains("TechHub-Demo", StringComparison.OrdinalIgnoreCase);
        isAdminPreview = SqliteDatabase.DatabasePath.Contains("Admin-Preview", StringComparison.OrdinalIgnoreCase);
        Text = isAdminPreview ? "TechHub Admin Preview | Sample data" : demoDatabase ? "TechHub Demo | Everyday technology" : "TechHub | Everyday technology";
        MinimumSize = new Size(960, 620); Size = new Size(1420, 900); BackColor = Theme.Canvas;
        Font = Theme.BodyFont; AutoScaleMode = AutoScaleMode.Dpi;
        Exception? initializationError = null;
        try { SqliteDatabase.Initialize(); } catch (Exception ex) { initializationError = ex; AppLog.Write(ex, "Database initialization"); }
        Shown += async (_, _) => await MailProxyLauncher.StartIfConfiguredAsync();
        BuildShell();
        if (initializationError is not null) ShowStartupError(initializationError);
        else
        {
            try
            {
                FirstAdministratorSetupRequired = Service.NeedsSetup;
                if (FirstAdministratorSetupRequired) ShowSetup(); else ShowLogin();
            }
            catch (Exception ex) { ShowStartupError(ex); }
        }
    }

    private void BuildShell()
    {
        var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Canvas };
        shellLayout = shell;
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 238)); shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        sidebar.Dock = DockStyle.Fill; sidebar.BackColor = Theme.Navy; sidebar.Padding = new Padding(18, 24, 14, 16);
        var sideLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        sideLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 82)); sideLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); sideLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 72));
        var brand = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Navy };
        var brandName = new Label { Text = "TECHHUB", AutoSize = true, ForeColor = Color.White, Font = new Font("Segoe UI", 16, FontStyle.Bold), Location = new Point(0, 14) };
        var brandTagline = Theme.Label("Everyday technology", 8, false, Color.FromArgb(198, 210, 225)); brandTagline.Location = new Point(2, 48);
        brand.Controls.AddRange([brandName, brandTagline]);
        nav.Dock = DockStyle.Fill; nav.FlowDirection = FlowDirection.TopDown; nav.WrapContents = false; nav.AutoScroll = true;
        identity.Text = ""; identity.Dock = DockStyle.Fill; identity.ForeColor = Color.FromArgb(198, 210, 225); identity.TextAlign = ContentAlignment.MiddleLeft;
        sideLayout.Controls.Add(brand, 0, 0); sideLayout.Controls.Add(nav, 0, 1); sideLayout.Controls.Add(identity, 0, 2); sidebar.Controls.Add(sideLayout);
        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Theme.Canvas };
        content.RowStyles.Add(new RowStyle(SizeType.Absolute, 68)); content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var top = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Padding = new Padding(24, 14, 18, 12) };
        var topText = Theme.Label(isAdminPreview ? "ADMIN PREVIEW · SAMPLE DATA" : "Your TechHub workspace", 10, true, isAdminPreview ? Theme.Blue : Theme.Muted);
        topText.Location = new Point(24, 23); top.Controls.Add(topText);
        themeToggle.Width = 124; languageToggle.Width = 96;
        StyleQuickButton(themeToggle); StyleQuickButton(languageToggle);
        themeToggle.Click += (_, _) => ApplyPreferences(Theme.Mode == ThemeMode.Light ? ThemeMode.Dark : ThemeMode.Light, Localization.Language, persist: true);
        languageToggle.Click += (_, _) => ApplyPreferences(Theme.Mode, Localization.Language == "en" ? "ar" : "en", persist: true);
        var quickSettings = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 238, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        quickSettings.Controls.Add(themeToggle); quickSettings.Controls.Add(languageToggle); top.Controls.Add(quickSettings);
        UpdateQuickSettingLabels();
        pageHost.Dock = DockStyle.Fill;
        content.Controls.Add(top, 0, 0); content.Controls.Add(pageHost, 0, 1);
        shell.Controls.Add(sidebar, 0, 0); shell.Controls.Add(content, 1, 0); Controls.Add(shell);
        Theme.Apply(this);
        UpdateQuickSettingLabels();
    }

    private static void StyleQuickButton(Button button)
    {
        button.Height = 38; button.FlatStyle = FlatStyle.Flat; button.BackColor = Theme.Surface; button.ForeColor = Theme.Text;
        button.FlatAppearance.BorderColor = Theme.Border; button.FlatAppearance.BorderSize = 1; button.Cursor = Cursors.Hand;
        button.Font = Theme.BodyFont; button.Margin = new Padding(4, 0, 0, 0);
    }

    private void UpdateQuickSettingLabels()
    {
        themeToggle.Text = Localization.Translate(Theme.Mode == ThemeMode.Light ? "Dark theme" : "Light theme");
        languageToggle.Text = Localization.Language == "en" ? "العربية" : "English";
        themeToggle.AccessibleName = themeToggle.Text; languageToggle.AccessibleName = languageToggle.Text;
        Localization.RememberText(themeToggle, Theme.Mode == ThemeMode.Light ? "Dark theme" : "Light theme");
        Localization.RememberText(languageToggle, Localization.Language == "en" ? "العربية" : "English");
        Localization.RememberAccessibleName(themeToggle, Theme.Mode == ThemeMode.Light ? "Dark theme" : "Light theme");
        Localization.RememberAccessibleName(languageToggle, Localization.Language == "en" ? "العربية" : "English");
    }

    public void ApplyPreferences(ThemeMode mode, string language, bool persist)
    {
        bool themeChanged = Theme.Mode != mode;
        bool languageChanged = Localization.Language != (language == "ar" ? "ar" : "en");
        Theme.SetMode(mode);
        Localization.SetLanguage(language);
        if (persist)
        {
            try { UserPreferences.Save(mode, Localization.Language); }
            catch (Exception ex)
            {
                AppLog.Write(ex, "Saving user preferences");
                MessageBox.Show(this,
                    Localization.Translate("Your display preferences could not be saved. The change will last until the application closes."),
                    Localization.Translate("TechHub"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        if (pageHost.Controls.Count > 0 && pageHost.Controls[0] is SettingsControl settings)
            settings.SynchronizePreferenceChoices();
        if (themeChanged) Theme.Apply(this);
        else if (languageChanged) Theme.ApplyLocalization(this);
        UpdateQuickSettingLabels();
    }

    public void RefreshCurrentPage()
    {
        if (pageHost.Controls.Count == 0) return;
        Control current = pageHost.Controls[0];
        if (current is LoginControl) ShowLogin();
        else if (current is RegisterControl) ShowRegister();
        else if (current is PasswordResetControl) ShowPasswordReset();
        else if (current is EmailVerificationControl) ShowEmailVerification(CurrentUser?.Email ?? "");
        else if (current is ShopControl) ShowShop();
        else if (current is OrdersControl) ShowOrders();
        else if (current is ContactControl) ShowContact();
        else if (current is AccountControl) ShowAccount();
        else if (current is AdminOverviewControl) ShowOverview();
        else if (current is AdminCatalogControl) ShowCatalog();
        else if (current is BannersControl) ShowBanners();
        else if (current is UsersControl) ShowUsers();
        else if (current is MessagesControl) ShowInbox();
        else if (current is SettingsControl) ShowSettings();
        else Theme.Apply(current);
    }

    private void RebuildNavigation()
    {
        if (CurrentUser is not null && !Service.IsAuthenticated(CurrentUser))
        {
            Service.Logout(CurrentUser);
            CurrentUser = null;
        }
        foreach (Control oldButton in nav.Controls.Cast<Control>().ToArray()) { nav.Controls.Remove(oldButton); oldButton.Dispose(); }
        identity.Text = CurrentUser is null ? "" : $"{CurrentUser.FullName}\n{CurrentUser.Email}";
        if (CurrentUser is null) { sidebar.Visible = false; if (shellLayout is not null) shellLayout.ColumnStyles[0].Width = 0; return; }
        sidebar.Visible = true;
        if (shellLayout is not null) shellLayout.ColumnStyles[0].Width = 238;
        AddNav("Shop", ShowShop);
        AddNav("Track an order", () => ShowTracking());
        if (!IsAdmin) AddNav("My orders", ShowOrders);
        AddNav("Contact support", ShowContact);
        AddNav("My account", ShowAccount);
        if (IsAdmin)
        {
            AddNav("Overview", ShowOverview);
            AddNav("Catalog", ShowCatalog);
            AddNav("Storefront banners", ShowBanners);
            AddNav("Orders desk", ShowOrders);
            AddNav("Tracking server", () => ShowControl(new TrackingControl(this, serverMode: true)));
            AddNav("Order report", () => ShowControl(new OrderReportControl(this)));
            AddNav("Users & access", ShowUsers);
            int unread = Service.UnreadMessages(CurrentUser);
            AddNav(unread > 0 ? $"Messages inbox · {unread}" : "Messages inbox", ShowInbox);
            AddNav("Settings", ShowSettings);
        }
        AddNav("Sign out", Logout);
    }

    private void AddNav(string label, Action action)
    {
        var button = new Button { Text = Localization.TranslateNavigationLabel(label), Width = 193, Height = 43, TextAlign = Localization.IsRightToLeft ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft, Padding = new Padding(10, 0, 10, 0),
            FlatStyle = FlatStyle.Flat, BackColor = Theme.Navy, ForeColor = Color.FromArgb(226, 234, 244),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular), Cursor = Cursors.Hand, Margin = new Padding(0, 3, 0, 2) };
        button.FlatAppearance.BorderSize = 0; button.FlatAppearance.MouseOverBackColor = Theme.NavyLight;
        button.AccessibleName = Localization.TranslateNavigationLabel(label);
        Localization.RememberText(button, label);
        Localization.RememberAccessibleName(button, label);
        button.Click += (_, _) => action(); nav.Controls.Add(button);
    }

    public void ShowLogin() { if (CurrentUser is not null) Service.Logout(CurrentUser); CurrentUser = null; RebuildNavigation(); ShowControl(new LoginControl(this)); }
    public void ShowSetup() { if (CurrentUser is not null) Service.Logout(CurrentUser); CurrentUser = null; RebuildNavigation(); ShowControl(new RegisterControl(this, setup: true)); }
    public void ShowRegister() => ShowControl(new RegisterControl(this, setup: false));
    public void ShowPasswordReset() => ShowControl(new PasswordResetControl(this));
    public void ShowEmailVerification(string email) => ShowControl(new EmailVerificationControl(this, email));
    public void SignIn(User user)
    {
        if (!Service.IsAuthenticated(user)) throw new UnauthorizedAccessException("Sign in is required to open TechHub.");
        if (CurrentUser is not null && !ReferenceEquals(CurrentUser, user)) Service.Logout(CurrentUser);
        CurrentUser = user; RebuildNavigation(); if (IsAdmin) ShowOverview(); else ShowShop();
    }
    public void RebuildAccountHeader() => RebuildNavigation();
    public void Logout() { if (CurrentUser is not null) Service.Logout(CurrentUser); CurrentUser = null; RebuildNavigation(); ShowLogin(); }
    public void ShowShop() { if (CurrentUser is null) { ShowLogin(); return; } ShowControl(new ShopControl(this)); }
    public void ShowOrders() { if (CurrentUser is null) return; ShowControl(new OrdersControl(this)); }
    internal void ShowTracking(string? number = null)
    {
        if (CurrentUser is not null) ShowControl(new TrackingControl(this, serverMode: false, number));
    }

    internal async void TrackActivity(Task task)
    {
        activities.Add(task);
        try { await task; }
        catch (Exception ex) { AppLog.Write(ex, "Finishing desktop activity"); }
        finally { activities.Remove(task); }
    }

    protected override async void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.Cancel || (!finishingActivities && activities.Count == 0)) return;
        e.Cancel = true;
        if (finishingActivities) return;
        finishingActivities = true;
        Enabled = false;
        var pending = activities.ToArray();
        foreach (Control page in pageHost.Controls.Cast<Control>().ToArray()) page.Dispose();
        try { await Task.WhenAll(pending); }
        catch (Exception ex) { AppLog.Write(ex, "Closing desktop activities"); }
        await Task.Yield();
        finishingActivities = false;
        Close();
    }
    public void ShowContact() { if (CurrentUser is null) return; ShowControl(new ContactControl(this)); }
    public void ShowAccount() { if (CurrentUser is null) return; ShowControl(new AccountControl(this)); }
    public void ShowOverview() { if (!IsAdmin) return; ShowControl(new AdminOverviewControl(this)); }
    public void ShowCatalog() { if (!IsAdmin) return; ShowControl(new AdminCatalogControl(this)); }
    public void ShowBanners() { if (!IsAdmin) return; ShowControl(new BannersControl(this)); }
    public void ShowUsers() { if (!IsAdmin) return; ShowControl(new UsersControl(this)); }
    public void ShowInbox() { if (!IsAdmin) return; ShowControl(new MessagesControl(this)); }
    public void ShowSettings() { if (!IsAdmin) return; ShowControl(new SettingsControl(this)); }

    private void ShowStartupError(Exception error)
    {
        DatabaseStartupFailed = true;
        CurrentUser = null; RebuildNavigation();
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Canvas, Padding = new Padding(48) };
        panel.Controls.Add(Theme.Label("TechHub could not open its local data", 22, true));
        panel.Controls.Add(Theme.Label("Close other TechHub instances, verify that the data folder is writable, and try again. TechHub did not delete or reset the database.", 11, false, Theme.Muted));
        panel.Controls.Add(Theme.Label("Diagnostic details were recorded locally.", 9, false, Theme.Muted));
        ShowControl(panel);
    }

    private void ShowControl(Control control)
    {
        Theme.Apply(control);
        pageHost.SuspendLayout();
        foreach (Control previous in pageHost.Controls.Cast<Control>().ToArray())
        {
            pageHost.Controls.Remove(previous);
            previous.Dispose();
        }
        control.Dock = DockStyle.Fill; pageHost.Controls.Add(control); pageHost.ResumeLayout();
    }
}
