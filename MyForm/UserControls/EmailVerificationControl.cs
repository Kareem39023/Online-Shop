using MyForm.Helpers;

namespace MyForm.UserControls;

public sealed class EmailVerificationControl : AppScreen
{
    private readonly string address;
    public EmailVerificationControl(MainForm main, string email) : base(main, "Verify your email", "Enter the single-use code sent to your inbox.")
    {
        address = email;
        var form = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White, Padding = new Padding(24), AutoSize = true, Width = 520 };
        var emailBox = Theme.Input("Email address"); emailBox.Text = email;
        var code = Theme.Input("Verification code");
        emailBox.MaxLength = 320; code.MaxLength = 256;
        form.Controls.Add(Theme.Label("Email verification", 15, true)); Add(form, "Email address", emailBox); Add(form, "One-time verification code", code);
        var verify = Theme.Button("Verify address", true, 340); verify.Click += async (_, _) => await RunBusyAsync(verify, async () =>
        {
            try
            {
                string emailAddress = emailBox.Text, verificationCode = code.Text;
                await Task.Run(() => Service.ConfirmEmail(emailAddress, verificationCode));
                Notice("Email address verified."); Main.ShowLogin();
            }
            catch (Exception ex) { Error(ex); }
        });
        var resend = Theme.Button("Send another code", false, 340); resend.Click += async (_, _) => await RunBusyAsync(resend, async () =>
        {
            try
            {
                string emailAddress = emailBox.Text;
                await Task.Run(async () => await Service.RequestEmailVerificationForAddressAsync(emailAddress));
                Notice("If an active account matches that address and mail is configured, a code will arrive shortly.");
            }
            catch (Exception ex) { Error(ex); }
        });
        form.Controls.Add(verify); form.Controls.Add(resend);
        var back = Theme.Button("Back to sign in", false, 180); back.Click += (_, _) => Main.ShowLogin(); form.Controls.Add(back);
        Body.Controls.Add(form);
    }
    private static void Add(FlowLayoutPanel parent, string title, Control input)
    {
        var group = new FlowLayoutPanel { Width = 390, Height = input.Height + 30, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        group.Controls.Add(Theme.Label(title, 9, true, Theme.Muted)); group.Controls.Add(input); parent.Controls.Add(group);
    }
}
