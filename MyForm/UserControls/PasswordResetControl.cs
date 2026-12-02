using MyForm.Helpers;

namespace MyForm.UserControls;

public sealed class PasswordResetControl : AppScreen
{
    public PasswordResetControl(MainForm main) : base(main, "Reset your password", "Request a single-use code by email, then choose a new password.")
    {
        var form = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White, Padding = new Padding(24), AutoSize = true, Width = 540 };
        var email = Theme.Input("you@example.com"); var code = Theme.Input("Paste the reset code");
        var password = Theme.Input("New password (8–128 characters)", true); var confirm = Theme.Input("Repeat new password", true);
        email.MaxLength = 320; code.MaxLength = 256; password.MaxLength = confirm.MaxLength = 128;
        form.Controls.Add(Theme.Label("Email reset", 15, true));
        Add(form, "Email address", email);
        var send = Theme.Button("Send reset code", true, 360); send.Click += async (_, _) => await RunBusyAsync(send, async () =>
        {
            try
            {
                string emailAddress = email.Text;
                await Task.Run(async () => await Service.RequestPasswordResetAsync(emailAddress));
                Notice("If an active account matches that email and mail is configured, a reset code will arrive shortly.");
            }
            catch { Notice("If an active account matches that email and mail is configured, a reset code will arrive shortly."); }
        });
        form.Controls.Add(send); Add(form, "Reset code", code); Add(form, "New password", password); Add(form, "Confirm new password", confirm);
        var complete = Theme.Button("Reset password", true, 360);
        form.Controls.Add(Theme.PasswordVisibility(password, confirm));
        complete.Click += async (_, _) => await RunBusyAsync(complete, async () =>
        {
            try
            {
                if (password.Text != confirm.Text) throw new InvalidOperationException("The passwords do not match.");
                string emailAddress = email.Text, resetCode = code.Text, replacement = password.Text;
                await Task.Run(() => Service.CompletePasswordReset(emailAddress, resetCode, replacement));
                Notice("Your password was changed. Sign in with your new password."); Main.ShowLogin();
            }
            catch (Exception ex) { Error(ex); }
        });
        var back = Theme.Button("Back to sign in", false, 190); back.Click += (_, _) => Main.ShowLogin();
        form.Controls.Add(complete); form.Controls.Add(back); Body.Controls.Add(form);
    }
    private static void Add(FlowLayoutPanel panel, string title, Control input)
    {
        var group = new FlowLayoutPanel { Width = 400, Height = input.Height + 30, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        group.Controls.Add(Theme.Label(title, 9, true, Theme.Muted)); group.Controls.Add(input); panel.Controls.Add(group);
    }
}
