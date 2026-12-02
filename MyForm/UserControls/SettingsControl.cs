using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;

namespace MyForm.UserControls;

public sealed class SettingsControl : AppScreen
{
    private readonly NumericUpDown shipping = new() { DecimalPlaces = 2, Maximum = 100000, Minimum = 0, Width = 220 };
    private readonly NumericUpDown freeOver = new() { DecimalPlaces = 2, Maximum = 1000000, Minimum = 0, Width = 220 };
    private readonly NumericUpDown lowStock = new() { Maximum = 100000, Minimum = 0, Width = 220 };
    private readonly TextBox adminEmail = Theme.Input("admin@example.com");
    private readonly TextBox senderName = Theme.Input("TechHub");
    private readonly TextBox senderEmail = Theme.Input("verified-sender@example.com");
    private readonly TextBox endpoint = Theme.Input("http://127.0.0.1:47831/email");
    private readonly TextBox testDestination = Theme.Input("Destination for one test email");
    private readonly Label proxyStatus = Theme.Label("Local mail service status has not been checked.", 9, false, Theme.Muted);
    private readonly ComboBox themeChoice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly ComboBox languageChoice = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };

    public SettingsControl(MainForm main) : base(main, "Settings", "Store shipping rules and connect the desktop app to its private local mail service.")
    {
        adminEmail.MaxLength = senderEmail.MaxLength = testDestination.MaxLength = 320; senderName.MaxLength = 120; endpoint.MaxLength = 500;
        themeChoice.Items.AddRange(["Light", "Dark"]); Localization.RegisterLocalizedItems(themeChoice, "Light", "Dark"); themeChoice.SelectedIndex = Theme.Mode == ThemeMode.Light ? 0 : 1;
        languageChoice.Items.AddRange(["English", "Arabic"]); Localization.RegisterLocalizedItems(languageChoice, "English", "Arabic"); languageChoice.SelectedIndex = Localization.Language == "en" ? 0 : 1;
        var setting = Service.Settings(main.CurrentUser!);
        shipping.Value = Math.Clamp(setting.ShippingFee, 0, shipping.Maximum); freeOver.Value = Math.Clamp(setting.FreeShippingOver, 0, freeOver.Maximum); lowStock.Value = Math.Clamp(setting.LowStockThreshold, 0, lowStock.Maximum);
        adminEmail.Text = setting.AdministratorEmail; senderName.Text = setting.SenderName; senderEmail.Text = setting.SenderEmail;
        endpoint.Text = Uri.TryCreate(setting.EmailServiceUrl, UriKind.Absolute, out var savedEndpoint) && savedEndpoint.Host == "127.0.0.1" && savedEndpoint.Port == 47831
            ? setting.EmailServiceUrl : "http://127.0.0.1:47831/email";
        var form = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = Color.White, Padding = new Padding(22), Width = 610 };
        form.Controls.Add(Theme.Label("Store configuration", 15, true));
        form.Controls.Add(Theme.Label("Appearance & language", 14, true)); Field(form, "Theme", themeChoice); Field(form, "Language", languageChoice);
        Field(form, "Shipping fee (EGP)", shipping); Field(form, "Free shipping from (EGP)", freeOver); Field(form, "Low-stock alert threshold", lowStock);
        form.Controls.Add(Theme.Label("Email configuration", 14, true)); Field(form, "Administrator alert address", adminEmail); Field(form, "Verified sender name", senderName); Field(form, "Verified sender email", senderEmail); Field(form, "Local service URL", endpoint); Field(form, "Destination for a one-time test", testDestination);
        var buttons = new FlowLayoutPanel { Width = 550, Height = 92, WrapContents = true };
        var save = Theme.Button("Save settings", true, 160); save.Click += async (_, _) => await RunBusyAsync(save, async () => { await SaveAsync(); });
        var test = Theme.Button("Send one test email", false, 190); test.Click += async (_, _) => await RunBusyAsync(test, SendTestAsync);
        var configure = Theme.Button("Configure Brevo", false, 145); configure.Click += async (_, _) => await RunBusyAsync(configure, ConfigureProxy);
        var start = Theme.Button("Start service", false, 145); start.Click += async (_, _) => await RunBusyAsync(start, StartProxy);
        var stop = Theme.Button("Stop service", false, 145); stop.Click += async (_, _) => await RunBusyAsync(stop, StopProxyAsync);
        var check = Theme.Button("Check status", false, 145); check.Click += async (_, _) => await RunBusyAsync(check, CheckProxyAsync);
        buttons.Controls.AddRange([save, test, configure, start, stop, check]); form.Controls.Add(buttons); form.Controls.Add(proxyStatus); Body.Controls.Add(form);
    }

    private static void Field(FlowLayoutPanel form, string label, Control input)
    {
        var field = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 500, Height = input.Height + 31, Margin = new Padding(0, 0, 0, 5) };
        field.Controls.Add(Theme.Label(label, 8, true, Theme.Muted)); field.Controls.Add(input); form.Controls.Add(field);
    }
    internal void SynchronizePreferenceChoices()
    {
        themeChoice.SelectedIndex = Theme.Mode == ThemeMode.Light ? 0 : 1;
        languageChoice.SelectedIndex = Localization.Language == "en" ? 0 : 1;
    }

    private async Task<bool> SaveAsync(bool notify = true)
    {
        try
        {
            var settings = new AppSetting { ShippingFee = shipping.Value, FreeShippingOver = freeOver.Value, LowStockThreshold = (int)lowStock.Value, AdministratorEmail = adminEmail.Text, SenderName = senderName.Text, SenderEmail = senderEmail.Text, EmailServiceUrl = endpoint.Text };
            await Task.Run(() => Service.SaveSettings(settings, Main.CurrentUser!));
            var selectedTheme = themeChoice.SelectedIndex == 1 ? ThemeMode.Dark : ThemeMode.Light;
            var selectedLanguage = languageChoice.SelectedIndex == 1 ? "ar" : "en";
            Main.ApplyPreferences(selectedTheme, selectedLanguage, persist: true);
            if (notify) Notice("Settings saved.");
            return true;
        }
        catch (Exception ex) { Error(ex); return false; }
    }
    private async Task SendTestAsync()
    {
        if (!await SaveAsync(notify: false)) return;
        try
        {
            var mail = new EmailNotifications(Service);
            string destination = string.IsNullOrWhiteSpace(testDestination.Text) ? adminEmail.Text : testDestination.Text;
            bool sent = await mail.SendTestAsync(destination);
            Notice(sent ? $"Brevo accepted one test email for {destination}." : "Test email failed: " + mail.LastError);
        }
        catch (Exception ex) { Error(ex); }
    }

    private void ConfigureProxy()
    {
        try { MailProxyLauncher.Configure(); proxyStatus.Text = "Complete the setup in the opened service window, then check status."; }
        catch (Exception ex) { Error(ex); }
    }

    private void StartProxy()
    {
        try { MailProxyLauncher.Start(); proxyStatus.Text = "Start requested. Check status in a moment."; }
        catch (Exception ex) { Error(ex); }
    }

    private async Task StopProxyAsync()
    {
        try { await MailProxyLauncher.StopAsync(); proxyStatus.Text = "Stop requested."; }
        catch (Exception ex) { Error(ex); }
    }

    private async Task CheckProxyAsync()
    {
        try { proxyStatus.Text = await new EmailNotifications(Service).ProxyStatusAsync(); }
        catch (Exception ex) { Error(ex); }
    }
}
