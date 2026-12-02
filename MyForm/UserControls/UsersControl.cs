using MyForm.Data;
using MyForm.Helpers;

namespace MyForm.UserControls;

public sealed class UsersControl : AppScreen
{
    private readonly System.Windows.Forms.Timer searchTimer = new() { Interval = 250 };
    private readonly DataGridView grid = new();
    private readonly TextBox search = Theme.Input("Search name or email");
    private readonly ComboBox roleFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145 };
    private readonly ComboBox stateFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 145 };
    private readonly TextBox name = Theme.Input("Full name");
    private readonly TextBox email = Theme.Input("name@example.com");
    private readonly TextBox phone = Theme.Input("Phone number");
    private readonly TextBox password = Theme.Input("Initial / replacement password (8–128 characters)", true);
    private readonly TextBox confirmPassword = Theme.Input("Confirm initial / replacement password", true);
    private readonly ComboBox role = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340 };
    private readonly CheckBox active = new() { Text = "Account active", Checked = true, AutoSize = true };
    private int selectedId;
    private bool loading;
    private int refreshRequest;

    public UsersControl(MainForm main) : base(main, "Users & access", "Create and edit accounts, reset passwords, and manage role and access status.")
    {
        name.MaxLength = 160; email.MaxLength = 320; phone.MaxLength = 24; password.MaxLength = confirmPassword.MaxLength = 128;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
        search.Width = 300; search.MaxLength = 120; search.TextChanged += (_, _) => ScheduleRefresh();
        searchTimer.Tick += (_, _) => { searchTimer.Stop(); RefreshUsers(); };
        roleFilter.Items.AddRange(["All roles", "Administrators", "Customers"]); Localization.RegisterLocalizedItems(roleFilter, "All roles", "Administrators", "Customers"); roleFilter.SelectedIndex = 0; roleFilter.SelectedIndexChanged += (_, _) => RefreshUsers();
        stateFilter.Items.AddRange(["All statuses", "Active", "Inactive"]); Localization.RegisterLocalizedItems(stateFilter, "All statuses", "Active", "Inactive"); stateFilter.SelectedIndex = 0; stateFilter.SelectedIndexChanged += (_, _) => RefreshUsers();
        var create = Theme.Button("New account", true, 130); create.Click += (_, _) => ClearEditor();
        var refresh = Theme.Button("Refresh", false, 100); refresh.Click += (_, _) => RefreshUsers();
        toolbar.Controls.AddRange([search, roleFilter, stateFilter, create, refresh]);

        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(0, 0, 0, 8) };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 63)); content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 37));
        ConfigureGrid(); grid.SelectionChanged += (_, _) => LoadSelected(); content.Controls.Add(grid, 0, 0);

        var editor = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Color.White, Padding = new Padding(18), Margin = new Padding(14, 0, 0, 0) };
        editor.Controls.Add(Theme.Label("Account details", 14, true));
        Field(editor, "Full name", name); Field(editor, "Email", email); Field(editor, "Phone", phone);
        role.Items.AddRange(["Customer", "Administrator"]); Localization.RegisterLocalizedItems(role, "Customer", "Administrator"); role.SelectedIndex = 0; Field(editor, "Role", role);
        Field(editor, "Set or replace password", password); Field(editor, "Confirm password", confirmPassword);
        editor.Controls.Add(Theme.PasswordVisibility(password, confirmPassword)); editor.Controls.Add(active);
        editor.Controls.Add(Theme.Label("Leave the password blank when editing account details.", 8, false, Theme.Muted));
        var save = Theme.Button("Save account", true, 320); save.Click += async (_, _) => await RunBusyAsync(save, SaveAccountAsync); editor.Controls.Add(save);
        var reset = Theme.Button("Reset password", false, 320); reset.Click += async (_, _) => await RunBusyAsync(reset, ResetPasswordAsync); editor.Controls.Add(reset);
        var verify = Theme.Button("Send email verification code", false, 320); verify.Click += async (_, _) => await RunBusyAsync(verify, SendVerificationAsync); editor.Controls.Add(verify);
        content.Controls.Add(editor, 1, 0); root.Controls.Add(toolbar, 0, 0); root.Controls.Add(content, 0, 1); Body.Controls.Add(root);
        ScheduleRefresh(); ClearEditor();
        Disposed += (_, _) => { searchTimer.Stop(); searchTimer.Dispose(); };
    }

    private void ConfigureGrid()
    {
        grid.AccessibleName = "Users table";
        grid.Dock = DockStyle.Fill; grid.ReadOnly = true; grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false;
        grid.AutoGenerateColumns = false; grid.MultiSelect = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.RowHeadersVisible = false; grid.BackgroundColor = Color.White; grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false; grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.NavyLight; grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9, FontStyle.Bold);
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", DataPropertyName = "Id", Visible = false });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Name", DataPropertyName = "FullName", Width = 170 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Email", DataPropertyName = "Email", Width = 205 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "RoleName", HeaderText = "Role", Width = 100 });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Active", DataPropertyName = "Active", Width = 60 });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Verified", DataPropertyName = "EmailVerified", Width = 68 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Registered", DataPropertyName = "RegisteredAt", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, DefaultCellStyle = { Format = "d" } });
        Theme.AddGridEmptyState(grid);
    }

    private void ScheduleRefresh()
    {
        Interlocked.Increment(ref refreshRequest);
        searchTimer.Stop(); searchTimer.Start();
    }

    private async void RefreshUsers()
    {
        int request = Interlocked.Increment(ref refreshRequest);
        string query = search.Text.Trim(); int selectedRole = roleFilter.SelectedIndex; int selectedState = stateFilter.SelectedIndex;
        User actor = Main.CurrentUser!;
        loading = true;
        try
        {
            var data = await Task.Run(() =>
            {
                var roleMap = Service.UserRoles(actor);
                var users = Service.Users(query, actor).Where(user =>
                {
                    string userRole = roleMap.GetValueOrDefault(user.RoleId, "Customer");
                    bool roleMatch = selectedRole switch { 1 => userRole.Equals("Admin", StringComparison.OrdinalIgnoreCase), 2 => userRole.Equals("Customer", StringComparison.OrdinalIgnoreCase), _ => true };
                    bool stateMatch = selectedState switch { 1 => user.Active, 2 => !user.Active, _ => true };
                    return roleMatch && stateMatch;
                }).ToList();
                return (roleMap, users);
            });
            if (IsDisposed || request != Volatile.Read(ref refreshRequest)) return;
            grid.DataSource = data.users;
            foreach (DataGridViewRow row in grid.Rows)
                if (row.DataBoundItem is User user) row.Cells["RoleName"].Value = data.roleMap.GetValueOrDefault(user.RoleId, "Customer");
        }
        catch (Exception ex) { if (!IsDisposed && request == Volatile.Read(ref refreshRequest)) Error(ex); }
        finally { if (!IsDisposed && request == Volatile.Read(ref refreshRequest)) loading = false; }
    }

    private void LoadSelected()
    {
        if (loading || grid.CurrentRow?.DataBoundItem is not User user) return;
        selectedId = user.Id; name.Text = user.FullName; email.Text = user.Email; phone.Text = user.Phone;
        role.SelectedIndex = Service.RoleName(user.RoleId).Equals("Admin", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        active.Checked = user.Active; password.Clear(); confirmPassword.Clear();
    }

    private void ClearEditor()
    {
        loading = true; selectedId = 0; grid.ClearSelection(); grid.CurrentCell = null;
        name.Clear(); email.Clear(); phone.Clear(); password.Clear(); confirmPassword.Clear(); role.SelectedIndex = 0; active.Checked = true; loading = false;
    }

    private async Task SaveAccountAsync()
    {
        try
        {
            if (password.Text != confirmPassword.Text) throw new InvalidOperationException("The passwords do not match.");
            int id = selectedId; string fullName = name.Text, emailAddress = email.Text, phoneNumber = phone.Text, newPassword = password.Text;
            bool admin = role.SelectedIndex == 1, enabled = active.Checked; User actor = Main.CurrentUser!;
            var saved = await Task.Run(() => Service.SaveUserAsAdmin(id, fullName, emailAddress, phoneNumber, admin, enabled, newPassword, actor));
            selectedId = saved.Id; password.Clear(); confirmPassword.Clear(); RefreshUsers(); Notice("Account details saved.");
        }
        catch (Exception ex) { Error(ex); }
    }

    private async Task ResetPasswordAsync()
    {
        if (selectedId == 0) { Notice("Select an existing account first."); return; }
        if (string.IsNullOrWhiteSpace(password.Text)) { Notice("Enter a replacement password first."); return; }
        if (password.Text != confirmPassword.Text) { Notice("The passwords do not match."); return; }
        try
        {
            int id = selectedId; string newPassword = password.Text; User actor = Main.CurrentUser!;
            await Task.Run(() => Service.ResetUserPassword(id, newPassword, actor));
            password.Clear(); confirmPassword.Clear(); Notice("Password reset. Share the replacement password with the user securely.");
        }
        catch (Exception ex) { Error(ex); }
    }

    private async Task SendVerificationAsync()
    {
        if (selectedId == 0) { Notice("Select an existing account first."); return; }
        try
        {
            int id = selectedId; User actor = Main.CurrentUser!;
            bool sent = await Task.Run(async () => await Service.RequestEmailVerificationAsync(id, actor));
            Notice(sent ? "Verification code sent." : "The address is already verified, or mail is unavailable / rate limited.");
            RefreshUsers();
        }
        catch (Exception ex) { Error(ex); }
    }

    private static void Field(FlowLayoutPanel parent, string label, Control input)
    {
        var group = new FlowLayoutPanel { Width = 350, Height = input.Height + 31, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 0, 5) };
        group.Controls.Add(Theme.Label(label, 8, true, Theme.Muted)); group.Controls.Add(input); parent.Controls.Add(group);
    }
}
