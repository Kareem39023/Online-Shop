using MyForm.Helpers;

namespace MyForm.UserControls;

public sealed class AccountControl : AppScreen
{
    public AccountControl(MainForm main) : base(main, "My account", "Update your name and contact details. A new password is optional.")
    {
        var user = Main.CurrentUser!;
        var form = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White, Padding = new Padding(24), AutoSize = true, Width = 570 };
        var name = Theme.Input("Full name"); name.Text = user.FullName;
        var email = Theme.Input("Email address"); email.Text = user.Email;
        var phone = Theme.Input("Phone number"); phone.Text = user.Phone;
        var address = Theme.Input("Street, building, city"); address.Text = Service.PrimaryAddress(user);
        var password = Theme.Input("New password (optional, 8–128 characters)", true);
        var confirmPassword = Theme.Input("Repeat new password", true);
        name.MaxLength = 160; email.MaxLength = 320; phone.MaxLength = 24; address.MaxLength = 500; password.MaxLength = confirmPassword.MaxLength = 128;
        form.Controls.Add(Theme.Label("Personal details", 15, true));
        var verified = Theme.Label(user.EmailVerified ? "Email verified" : "Email not verified", 9, true, user.EmailVerified ? Theme.Green : Color.DarkOrange);
        form.Controls.Add(verified);
        if (!user.EmailVerified)
        {
            var verification = Theme.Button("Verify email address", false, 360); verification.Click += async (_, _) => await RunBusyAsync(verification, async () =>
            {
                try
                {
                    bool sent = await Task.Run(async () => await Service.RequestEmailVerificationAsync(user.Id, user));
                    if (sent) Main.ShowEmailVerification(user.Email);
                    else Notice("The code could not be sent. Check the local mail service or try again later.");
                }
                catch (Exception ex) { Error(ex); }
            });
            form.Controls.Add(verification);
        }
        Add(form, "Full name", name); Add(form, "Email", email); Add(form, "Phone", phone); Add(form, "Delivery address", address); Add(form, "New password", password); Add(form, "Confirm new password", confirmPassword);
        form.Controls.Add(Theme.PasswordVisibility(password, confirmPassword));
        var save = Theme.Button("Save changes", true, 360); save.Click += async (_, _) => await RunBusyAsync(save, async () =>
        {
            try
            {
                if (password.Text != confirmPassword.Text) throw new InvalidOperationException("The passwords do not match.");
                bool emailChanged = !user.Email.Equals(email.Text.Trim(), StringComparison.OrdinalIgnoreCase);
                string nameValue = name.Text, emailValue = email.Text, phoneValue = phone.Text, passwordValue = password.Text, addressValue = address.Text;
                await Task.Run(() => Service.UpdateProfile(user, nameValue, emailValue, phoneValue, passwordValue, addressValue));
                password.Clear(); confirmPassword.Clear();
                if (emailChanged)
                {
                    bool sent = await Task.Run(async () => await Service.RequestEmailVerificationAsync(user.Id, user));
                    if (sent) { Main.ShowEmailVerification(user.Email); return; }
                }
                Notice("Your account was updated."); Main.ShowAccount();
            }
            catch (Exception ex) { Error(ex); }
        });
        form.Controls.Add(save); Body.Controls.Add(form);
    }
    private static void Add(FlowLayoutPanel panel, string title, Control input)
    {
        var group = new FlowLayoutPanel { Width = 400, Height = input.Height + 30, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        group.Controls.Add(Theme.Label(title, 9, true, Theme.Muted)); group.Controls.Add(input); panel.Controls.Add(group);
    }
}
