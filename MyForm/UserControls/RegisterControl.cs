using MyForm.Data;
using MyForm.Helpers;

namespace MyForm.UserControls;

public sealed class RegisterControl : AppScreen
{
    private readonly Dictionary<string, (TextBox Input, Label Error)> fields = new();
    private readonly FlowLayoutPanel form;
    private readonly Button create;
    private readonly Label formError;
    private readonly bool setup;
    private Button? back;
    private bool submitting;

    public RegisterControl(MainForm main, bool setup) : base(main, setup ? "Set up TechHub" : "Create your account", setup ? "Create the first administrator account for this local store." : "Your contact and delivery details stay in the local TechHub database.")
    {
        this.setup = setup;
        var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(12, 10, 12, 20) };
        center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); center.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 590)); center.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        form = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Surface, Padding = new Padding(18) };
        center.Controls.Add(form, 1, 0);
        var name = Theme.Input("Your full name"); var email = Theme.Input("you@example.com"); var phone = Theme.Input("Phone number"); var address = Theme.Input("Street, building, city"); var password = Theme.Input("8–128 characters, including a letter and number", true); var confirm = Theme.Input("Repeat password", true);
        name.MaxLength = 160; email.MaxLength = 320; phone.MaxLength = 24; address.MaxLength = 500;
        // Let the service reject overlong passwords; do not silently truncate a pasted password to 128.
        password.MaxLength = confirm.MaxLength = 32767;
        void Field(string key, string title, TextBox input)
        {
            input.Name = "Registration" + key;
            input.Width = 470; input.Margin = new Padding(0, 2, 0, 5);
            var label = Theme.Label(title, 9, true, Theme.Muted); label.Margin = new Padding(0, 1, 0, 2);
            var box = new FlowLayoutPanel { Width = 510, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(510, input.Height + 25), FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
            var error = FeedbackLabel("Registration" + key + "Error");
            fields.Add(key, (input, error));
            box.Controls.Add(label); box.Controls.Add(input); box.Controls.Add(error); form.Controls.Add(box);
        }
        Field("FullName", "Full name", name); Field("Email", "Email", email); Field("Phone", "Phone", phone);
        if (!setup) Field("Address", "Delivery address", address);
        Field("Password", "Password", password); Field("ConfirmPassword", "Confirm password", confirm);
        form.Controls.Add(Theme.PasswordVisibility(password, confirm));
        formError = FeedbackLabel("RegistrationFormError");
        form.Controls.Add(formError);
        create = Theme.Button(setup ? "Create administrator" : "Create customer account", true, 470);
        create.Name = "RegistrationSubmit";
        create.Margin = new Padding(0, 2, 0, 4);
        create.Click += async (_, _) => await SubmitAsync();
        form.Controls.Add(create);
        if (!setup)
        {
            back = Theme.Button("Back to sign in", false, 470); back.Margin = new Padding(0, 2, 0, 4); back.Click += (_, _) => Main.ShowLogin(); form.Controls.Add(back);
        }
        Body.Controls.Add(center);
    }

    private static Label FeedbackLabel(string name) => new()
    {
        Name = name, AutoSize = true, MaximumSize = new Size(470, 0),
        ForeColor = Color.IndianRed, BackColor = Color.Transparent, Font = new Font("Segoe UI", 9),
        Margin = new Padding(0, 2, 0, 8), Visible = false, AccessibleRole = AccessibleRole.Alert
    };

    private static void SetFeedback(Label label, string key)
    {
        label.Text = Localization.TranslateMessage(key);
        label.AccessibleName = label.Text;
        Localization.RememberText(label, key);
        Localization.RememberAccessibleName(label, key);
        label.Visible = key.Length > 0;
    }

    // The button and integration checks run this same submission path.
    internal async Task SubmitAsync()
    {
        if (submitting || IsDisposed) return;
        submitting = true;
        try
        {
            await RunBusyAsync(create, async () =>
            {
                SetFeedback(formError, "");
                foreach (var field in fields.Values) { SetFeedback(field.Error, ""); field.Input.ReadOnly = true; }
                if (back is not null) back.Enabled = false;
                try
                {
                    string fullName = fields["FullName"].Input.Text, email = fields["Email"].Input.Text, phone = fields["Phone"].Input.Text;
                    string password = fields["Password"].Input.Text, confirmation = fields["ConfirmPassword"].Input.Text;
                    string address = fields.TryGetValue("Address", out var addressField) ? addressField.Input.Text : "";
                    if (password != confirmation) throw new FieldValidationException("ConfirmPassword", RegistrationValidationMessages.PasswordMismatch);
                    // Preserve every password character. Only the service normalizes the email.
                    User user = await Task.Run(() => setup
                        ? Service.CreateInitialAdmin(fullName, email, phone, password)
                        : Service.Register(fullName, email, phone, password, address));
                    if (IsDisposed) return;
                    if (setup) { Main.SignIn(user); return; }
                    bool sent = false;
                    try { sent = await Task.Run(() => Service.RequestEmailVerificationAsync(user.Id, user)); }
                    catch (Exception ex) { AppLog.Write(ex, "Registration verification email after account commit"); }
                    if (IsDisposed) return;
                    if (sent) Main.ShowEmailVerification(user.Email);
                    else
                    {
                        // The account is already committed. An email failure must not invite duplicate registration.
                        Notice("Your account was created. Email verification is waiting for the local mail service setup.");
                        Main.SignIn(user);
                    }
                }
                catch (FieldValidationException ex)
                {
                    if (IsDisposed) return;
                    if (fields.TryGetValue(ex.Field, out var field))
                    {
                        SetFeedback(field.Error, ex.Message);
                        field.Input.Focus();
                        form.ScrollControlIntoView(field.Error);
                    }
                    else SetFeedback(formError, ex.Message);
                }
                catch (Exception ex)
                {
                    AppLog.Write(ex, "Registration submission");
                    if (!IsDisposed) SetFeedback(formError, RegistrationValidationMessages.GenericFailure);
                }
                finally
                {
                    if (!IsDisposed)
                    {
                        foreach (var field in fields.Values) field.Input.ReadOnly = false;
                        if (back is not null) back.Enabled = true;
                    }
                }
            });
        }
        finally { submitting = false; }
    }
}
