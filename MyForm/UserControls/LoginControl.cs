using MyForm.Helpers;

namespace MyForm.UserControls;

public sealed class LoginControl : AppScreen
{
    public LoginControl(MainForm main) : base(main, "Welcome to TechHub", "Sign in to your account to continue.")
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(30, 18, 30, 30) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        var hero = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Navy, Padding = new Padding(30) };
        var heroLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Color.Transparent };
        heroLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heroLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        heroLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        heroLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        heroLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var heroTitle = new Label { Text = "Technology\nthat fits your day.", ForeColor = Color.White, Font = new Font("Segoe UI", 26, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 8, 0, 20) };
        var heroText = new Label { Text = "Discover trusted devices, useful accessories, and a simpler way to shop.", ForeColor = Color.FromArgb(208, 221, 238), Font = new Font("Segoe UI", 11), AutoSize = true, Margin = new Padding(0, 0, 0, 22) };
        var badge = new Label { Text = "SECURE LOCAL STORE", ForeColor = Color.White, BackColor = Theme.Blue, AutoSize = true, Padding = new Padding(12, 8, 12, 8), Font = new Font("Segoe UI", 9, FontStyle.Bold), Margin = new Padding(0, 2, 0, 0) };
        heroLayout.Controls.Add(heroTitle, 0, 0); heroLayout.Controls.Add(heroText, 0, 1); heroLayout.Controls.Add(badge, 0, 2);
        void ResizeHeroText()
        {
            int textWidth = Math.Max(180, hero.ClientSize.Width - hero.Padding.Horizontal - heroLayout.Padding.Horizontal);
            heroTitle.MaximumSize = new Size(textWidth, 0);
            heroText.MaximumSize = new Size(textWidth, 0);
        }
        hero.SizeChanged += (_, _) => ResizeHeroText();
        hero.Controls.Add(heroLayout);

        var form = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(32, 55, 20, 20), BackColor = Color.White };
        var email = Theme.Input("you@example.com"); email.MaxLength = 320; var password = Theme.Input("Your password", true); password.MaxLength = 128;
        void ResizeFormFields()
        {
            int width = Math.Clamp(form.ClientSize.Width - form.Padding.Horizontal - 18, 220, 360);
            email.Width = password.Width = width;
        }
        form.Controls.Add(Theme.Label("Sign in", 22, true)); form.Controls.Add(Theme.Label("Use the email address linked to your account.", 9, false, Theme.Muted));
        form.Controls.Add(Theme.Label("Email", 9, true, Theme.Muted)); form.Controls.Add(email);
        form.Controls.Add(Theme.Label("Password", 9, true, Theme.Muted)); form.Controls.Add(password);
        form.Controls.Add(Theme.PasswordVisibility(password));
        var signIn = Theme.Button("Sign in", true, 360); signIn.Click += async (_, _) => await RunBusyAsync(signIn, async () =>
        {
            try
            {
                string emailValue = email.Text;
                string passwordValue = password.Text;
                var user = await Task.Run(() => Service.Login(emailValue, passwordValue));
                if (user is null) throw new InvalidOperationException("Email or password is incorrect, or the account is inactive.");
                Main.SignIn(user);
            }
            catch (Exception ex) { Error(ex); }
        });
        var register = Theme.Button("Create an account", false, 360); register.Click += (_, _) => Main.ShowRegister();
        var forgot = Theme.Button("Forgot password?", false, 360); forgot.Click += (_, _) => Main.ShowPasswordReset();
        void ResizeButtons(object? _, EventArgs __)
        {
            int width = Math.Clamp(form.ClientSize.Width - form.Padding.Horizontal - 18, 220, 360);
            signIn.Width = register.Width = forgot.Width = width;
        }
        form.SizeChanged += ResizeButtons;
        form.SizeChanged += (_, _) => ResizeFormFields();
        form.Controls.Add(signIn); form.Controls.Add(register); form.Controls.Add(forgot);
        layout.Controls.Add(hero, 0, 0); layout.Controls.Add(form, 1, 0); Body.Controls.Add(layout);
        ResizeFormFields(); ResizeButtons(this, EventArgs.Empty); ResizeHeroText();
    }
}
