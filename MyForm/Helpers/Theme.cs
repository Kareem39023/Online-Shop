using System.Runtime.CompilerServices;
using System.Collections.Concurrent;

namespace MyForm.Helpers;

public enum ThemeMode { Light, Dark }

public static class Theme
{
    private sealed record Palette(Color Canvas, Color Surface, Color Text, Color Muted, Color Border,
        Color Primary, Color PrimaryHover, Color Nav, Color NavHover, Color Success, Color GridAlternate);

    private static readonly Palette Light = new(
        Color.FromArgb(244, 247, 251), Color.White, Color.FromArgb(31, 42, 57), Color.FromArgb(100, 116, 139),
        Color.FromArgb(220, 228, 238), Color.FromArgb(37, 99, 235), Color.FromArgb(29, 78, 216),
        Color.FromArgb(18, 31, 51), Color.FromArgb(35, 53, 78), Color.FromArgb(26, 148, 110), Color.FromArgb(246, 249, 253));
    private static readonly Palette Dark = new(
        Color.FromArgb(15, 23, 42), Color.FromArgb(23, 34, 53), Color.FromArgb(229, 237, 247), Color.FromArgb(162, 177, 198),
        Color.FromArgb(51, 65, 85), Color.FromArgb(76, 141, 255), Color.FromArgb(59, 123, 240),
        Color.FromArgb(11, 19, 36), Color.FromArgb(34, 51, 77), Color.FromArgb(52, 211, 153), Color.FromArgb(27, 41, 61));

    private static readonly ConditionalWeakTable<Control, OriginalStyle> OriginalStyles = new();
    private static readonly ConditionalWeakTable<ComboBox, object> ComboFormatHooks = new();
    private static readonly ConditionalWeakTable<DataGridView, object> GridFormatHooks = new();
    private static readonly ConditionalWeakTable<Control, object> DynamicControlHooks = new();
    private static readonly ConditionalWeakTable<FlowLayoutPanel, OriginalFlowDirection> OriginalFlowDirections = new();
    private static readonly ConditionalWeakTable<Control, OriginalTextAlignment> OriginalTextAlignments = new();
    private sealed record OriginalStyle(Color BackColor, Color ForeColor);
    private sealed record OriginalFlowDirection(FlowDirection Value);
    private sealed record OriginalTextAlignment(ContentAlignment Value);
    private static readonly ConcurrentDictionary<(float Size, FontStyle Style), Font> Fonts = new();
    private static Font FontFor(float size, FontStyle style) => Fonts.GetOrAdd((size, style), key => new Font("Segoe UI", key.Size, key.Style, GraphicsUnit.Point));

    public static ThemeMode Mode { get; private set; } = ThemeMode.Light;
    private static Palette Current => Mode == ThemeMode.Dark ? Dark : Light;
    public static Color Navy => Current.Nav;
    public static Color NavyLight => Current.NavHover;
    public static Color Blue => Current.Primary;
    public static Color Canvas => Current.Canvas;
    public static Color Surface => Current.Surface;
    public static Color Text => Current.Text;
    public static Color Muted => Current.Muted;
    public static Color Border => Current.Border;
    public static Color Green => Current.Success;
    public static Color GridAlternate => Current.GridAlternate;
    public static Font BodyFont { get; } = new("Segoe UI", 10F, FontStyle.Regular, GraphicsUnit.Point);

    public static void SetMode(ThemeMode mode) => Mode = mode;

    public static Label Label(string text, int size = 10, bool bold = false, Color? color = null)
    {
        var label = new Label
        {
            Text = text, AutoSize = true, Font = FontFor(size, bold ? FontStyle.Bold : FontStyle.Regular),
            ForeColor = color ?? Text, BackColor = Color.Transparent, Margin = new Padding(0, 4, 0, 8), AccessibleName = text
        };
        Localization.RememberText(label, text);
        Localization.RememberAccessibleName(label, text);
        return label;
    }

    public static TextBox Input(string placeholder = "", bool password = false)
    {
        var input = new TextBox
        {
            PlaceholderText = placeholder, UseSystemPasswordChar = password, Font = BodyFont,
            BorderStyle = BorderStyle.FixedSingle, BackColor = Surface, ForeColor = Text,
            Width = 360, Height = 38, Margin = new Padding(0, 4, 12, 12), AccessibleName = placeholder
        };
        Localization.RememberPlaceholder(input, placeholder);
        Localization.RememberAccessibleName(input, placeholder);
        return input;
    }

    public static CheckBox PasswordVisibility(params TextBox[] fields)
    {
        var toggle = new CheckBox
        {
            Text = "Show password", AutoSize = true, Font = BodyFont, ForeColor = Text,
            Margin = new Padding(0, 3, 0, 9), AccessibleName = "Show password"
        };
        Localization.RememberText(toggle, "Show password");
        Localization.RememberAccessibleName(toggle, "Show password");
        toggle.CheckedChanged += (_, _) =>
        {
            foreach (TextBox field in fields) field.UseSystemPasswordChar = !toggle.Checked;
            string label = toggle.Checked ? "Hide password" : "Show password";
            toggle.Text = Localization.Translate(label);
            toggle.AccessibleName = toggle.Text;
            Localization.RememberText(toggle, label);
            Localization.RememberAccessibleName(toggle, label);
        };
        return toggle;
    }

    public static Button Button(string text, bool primary = false, int width = 140)
    {
        var button = new Button
        {
            Text = text, Width = width, MinimumSize = new Size(96, 40), Height = 40, AutoSize = false,
            FlatStyle = FlatStyle.Flat, BackColor = primary ? Blue : Surface,
            ForeColor = primary ? Color.White : Text, Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Cursor = Cursors.Hand, Margin = new Padding(0, 4, 10, 8), AccessibleName = text, Padding = new Padding(8, 0, 8, 0)
        };
        button.FlatAppearance.BorderColor = primary ? Blue : Border;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.MouseOverBackColor = primary ? Current.PrimaryHover : Current.GridAlternate;
        button.FlatAppearance.MouseDownBackColor = primary ? Current.PrimaryHover : Current.Border;
        Localization.RememberText(button, text);
        Localization.RememberAccessibleName(button, text);
        return button;
    }

    public static FlowLayoutPanel Stack(int padding = 24) => new()
    {
        Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
        WrapContents = false, Padding = new Padding(padding), BackColor = Canvas
    };

    public static Panel Card(Control? content = null)
    {
        var card = new Panel { BackColor = Surface, Padding = new Padding(18), Margin = new Padding(0, 0, 14, 14), BorderStyle = BorderStyle.FixedSingle, Width = 290, Height = 122 };
        if (content is not null) card.Controls.Add(content);
        return card;
    }

    public static void Field(FlowLayoutPanel panel, string label, Control control)
    {
        var group = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = Math.Max(200, control.Width + 4), Height = control.Height + 34, Margin = new Padding(0, 0, 18, 8) };
        group.Controls.Add(Label(label, 9, true, Muted)); group.Controls.Add(control); panel.Controls.Add(group);
    }

    public static void AddGridEmptyState(DataGridView grid, string text = "No records to display.")
    {
        var empty = Label(text, 10, false, Muted);
        empty.AutoSize = false;
        empty.Margin = Padding.Empty;
        empty.TextAlign = ContentAlignment.MiddleCenter;
        empty.AccessibleName = text;
        grid.Controls.Add(empty);
        void Update()
        {
            int header = grid.ColumnHeadersVisible ? grid.ColumnHeadersHeight : 0;
            empty.Bounds = new Rectangle(0, header, grid.ClientSize.Width, Math.Max(0, grid.ClientSize.Height - header));
            empty.Visible = grid.DataSource is null || grid.Rows.Cast<DataGridViewRow>().All(row => row.IsNewRow);
        }
        grid.SizeChanged += (_, _) => Update();
        grid.DataSourceChanged += (_, _) => Update();
        grid.RowsAdded += (_, _) => Update();
        grid.RowsRemoved += (_, _) => Update();
        grid.DataBindingComplete += (_, _) => Update();
        Update();
    }

    public static void Apply(Control root)
    {
        ApplyOne(root);
        foreach (Control child in root.Controls) Apply(child);
    }

    public static void ApplyLocalization(Control root)
    {
        var tree = new List<Control>();
        SuspendTree(root, tree);
        try { ApplyLocalizationTree(root); }
        finally
        {
            for (int i = tree.Count - 1; i >= 0; i--)
                if (!tree[i].IsDisposed) tree[i].ResumeLayout(false);
            if (!root.IsDisposed) root.PerformLayout();
        }
    }

    private static void SuspendTree(Control control, List<Control> controls)
    {
        if (control.IsDisposed) return;
        control.SuspendLayout();
        controls.Add(control);
        foreach (Control child in control.Controls) SuspendTree(child, controls);
    }

    private static void ApplyLocalizationTree(Control control)
    {
        if (control.IsDisposed) return;
        ApplyLocalizationOne(control);
        foreach (Control child in control.Controls) ApplyLocalizationTree(child);
    }

    private static void ApplyOne(Control control)
    {
        var original = OriginalStyles.GetValue(control, c => new OriginalStyle(c.BackColor, c.ForeColor));
        if (!DynamicControlHooks.TryGetValue(control, out _))
        {
            control.ControlAdded += (_, args) => { if (args.Control is { } child) Apply(child); };
            DynamicControlHooks.Add(control, new object());
        }
        if (IsTextualControl(control)) control.Font = FontFor(Math.Max(8, control.Font.Size), control.Font.Bold ? FontStyle.Bold : FontStyle.Regular);
        if (original.BackColor != Color.Transparent) control.BackColor = MapColor(original.BackColor, isForeground: false);
        if (original.ForeColor != Color.Transparent) control.ForeColor = MapColor(original.ForeColor, isForeground: true);

        switch (control)
        {
            case Form form:
                form.BackColor = Canvas;
                form.ForeColor = Text;
                form.Font = BodyFont;
                break;
            case UserControl:
                control.BackColor = Canvas; control.ForeColor = Text;
                break;
            case TextBoxBase textBox:
                textBox.BackColor = Surface; textBox.ForeColor = Text;
                break;
            case ComboBox combo:
                combo.BackColor = Surface; combo.ForeColor = Text;
                combo.FormattingEnabled = true;
                if (!ComboFormatHooks.TryGetValue(combo, out _))
                {
                    combo.Format += (_, args) =>
                    {
                        if (args.ListItem is not null)
                        {
                            string value = args.ListItem.ToString() ?? "";
                            if (Localization.IsLocalizedItem(combo, value)) args.Value = Localization.Translate(value);
                        }
                    };
                    ComboFormatHooks.Add(combo, new object());
                }
                break;
            case Button button when !button.FlatAppearance.BorderColor.IsEmpty:
                button.FlatAppearance.BorderColor = button.BackColor == Blue ? Blue : Border;
                button.FlatAppearance.MouseOverBackColor = button.BackColor == Blue ? Current.PrimaryHover : Current.GridAlternate;
                button.FlatAppearance.MouseDownBackColor = button.BackColor == Blue ? Current.PrimaryHover : Current.Border;
                break;
            case DataGridView grid:
                ApplyGrid(grid);
                break;
        }

        ApplyLocalizationOne(control);
    }

    private static void ApplyLocalizationOne(Control control)
    {
        bool rtl = Localization.IsRightToLeft;
        if (control is Form form)
        {
            RightToLeft direction = rtl ? RightToLeft.Yes : RightToLeft.No;
            if (form.RightToLeft != direction) form.RightToLeft = direction;
            if (form.RightToLeftLayout != rtl) form.RightToLeftLayout = rtl;
        }
        if (control is FlowLayoutPanel flow && flow.FlowDirection is FlowDirection.LeftToRight or FlowDirection.RightToLeft)
        {
            FlowDirection originalDirection = OriginalFlowDirections.GetValue(flow, panel => new OriginalFlowDirection(panel.FlowDirection)).Value;
            FlowDirection target = rtl
                ? originalDirection == FlowDirection.LeftToRight ? FlowDirection.RightToLeft : FlowDirection.LeftToRight
                : originalDirection;
            if (flow.FlowDirection != target) flow.FlowDirection = target;
        }
        if (control is TextBox textBox)
        {
            HorizontalAlignment alignment = rtl ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            if (textBox.TextAlign != alignment) textBox.TextAlign = alignment;
            Localization.ApplyPlaceholder(textBox);
        }
        if (control is System.Windows.Forms.Label or System.Windows.Forms.Button) SetTextAlignment(control);
        RightToLeft targetDirection = rtl ? RightToLeft.Yes : RightToLeft.No;
        if (control.RightToLeft != targetDirection) control.RightToLeft = targetDirection;
        if (control is DataGridView grid) ApplyGridLocalization(grid);
        LocalizeControl(control);
        Localization.ApplyAccessibleName(control);
    }

    private static bool IsTextualControl(Control control) => control is System.Windows.Forms.Label or System.Windows.Forms.Button or TextBoxBase or ComboBox or CheckBox or RadioButton;

    private static void SetTextAlignment(Control control)
    {
        ContentAlignment original = OriginalTextAlignments.GetValue(control, c => new OriginalTextAlignment(c switch
        {
            System.Windows.Forms.Label label => label.TextAlign,
            System.Windows.Forms.Button button => button.TextAlign,
            _ => ContentAlignment.MiddleLeft
        })).Value;
        ContentAlignment aligned = Localization.IsRightToLeft ? MirrorAlignment(original) : original;
        if (control is System.Windows.Forms.Label labelControl && labelControl.TextAlign != aligned) labelControl.TextAlign = aligned;
        if (control is System.Windows.Forms.Button buttonControl && buttonControl.TextAlign != aligned) buttonControl.TextAlign = aligned;
    }

    private static ContentAlignment MirrorAlignment(ContentAlignment alignment) => alignment switch
    {
        ContentAlignment.TopLeft => ContentAlignment.TopRight,
        ContentAlignment.TopRight => ContentAlignment.TopLeft,
        ContentAlignment.MiddleLeft => ContentAlignment.MiddleRight,
        ContentAlignment.MiddleRight => ContentAlignment.MiddleLeft,
        ContentAlignment.BottomLeft => ContentAlignment.BottomRight,
        ContentAlignment.BottomRight => ContentAlignment.BottomLeft,
        _ => alignment
    };

    private static Color MapColor(Color value, bool isForeground)
    {
        if (value == Light.Nav || value == Dark.Nav || value == Color.FromArgb(18, 31, 51)) return Navy;
        if (value == Light.NavHover || value == Dark.NavHover || value == Color.FromArgb(35, 53, 78)) return NavyLight;
        if (value == Light.Primary || value == Dark.Primary || value == Color.FromArgb(42, 112, 221)) return Blue;
        if (value == Light.Canvas || value == Dark.Canvas || value == Color.FromArgb(246, 248, 251)) return Canvas;
        if (value == Light.Text || value == Dark.Text || value == Color.FromArgb(31, 42, 57)) return Text;
        if (value == Light.Muted || value == Dark.Muted || value == Color.FromArgb(112, 126, 146)) return Muted;
        if (value == Light.Border || value == Dark.Border || value == Color.FromArgb(224, 230, 238)) return Border;
        if (value == Light.Success || value == Dark.Success || value == Color.FromArgb(26, 148, 110)) return Green;
        if (value == Color.White || value == Color.FromArgb(255, 255, 255)) return isForeground ? Color.White : Surface;
        if (value == Light.Surface || value == Dark.Surface) return isForeground ? Text : Surface;
        if ((value == Color.Black || value == SystemColors.ControlText) && isForeground) return Text;
        return value;
    }

    private static void ApplyGrid(DataGridView grid)
    {
        grid.BackgroundColor = Surface; grid.GridColor = Border; grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false; grid.RowHeadersVisible = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = NavyLight;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
        grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(8, 6, 8, 6);
        grid.ColumnHeadersHeight = 40; grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.DefaultCellStyle.BackColor = Surface; grid.DefaultCellStyle.ForeColor = Text;
        grid.DefaultCellStyle.SelectionBackColor = Blue; grid.DefaultCellStyle.SelectionForeColor = Color.White;
        grid.DefaultCellStyle.Padding = new Padding(7, 5, 7, 5); grid.DefaultCellStyle.Font = BodyFont;
        grid.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
        grid.AlternatingRowsDefaultCellStyle.BackColor = GridAlternate;
        grid.RowTemplate.Height = Math.Max(34, grid.RowTemplate.Height);
        grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
        grid.ScrollBars = ScrollBars.Both;
        ApplyGridLocalization(grid);
    }

    private static void ApplyGridLocalization(DataGridView grid)
    {
        RightToLeft direction = Localization.IsRightToLeft ? RightToLeft.Yes : RightToLeft.No;
        if (grid.RightToLeft != direction) grid.RightToLeft = direction;
        foreach (DataGridViewColumn column in grid.Columns)
        {
            DataGridViewContentAlignment headerAlignment = Localization.IsRightToLeft ? DataGridViewContentAlignment.MiddleRight : DataGridViewContentAlignment.MiddleLeft;
            if (column.HeaderCell.Style.Alignment != headerAlignment) column.HeaderCell.Style.Alignment = headerAlignment;
            DataGridViewContentAlignment cellAlignment = column is DataGridViewCheckBoxColumn
                ? DataGridViewContentAlignment.MiddleCenter
                : Localization.IsRightToLeft ? DataGridViewContentAlignment.MiddleRight : DataGridViewContentAlignment.MiddleLeft;
            if (column.DefaultCellStyle.Alignment != cellAlignment) column.DefaultCellStyle.Alignment = cellAlignment;
        }
        if (!GridFormatHooks.TryGetValue(grid, out _))
        {
            grid.CellFormatting += (_, args) =>
            {
                if (args.Value is string value && args.ColumnIndex >= 0 &&
                    (grid.Columns[args.ColumnIndex].DataPropertyName is "Status" or "RoleName") && Localization.HasTranslation(value))
                {
                    args.Value = Localization.Translate(value);
                    args.FormattingApplied = true;
                }
            };
            GridFormatHooks.Add(grid, new object());
        }
    }

    private static void LocalizeControl(Control control)
    {
        if (control is DataGridView grid)
        {
            foreach (DataGridViewColumn column in grid.Columns)
            {
                column.Tag ??= column.HeaderText;
                column.HeaderText = Localization.Translate(column.Tag as string ?? column.HeaderText);
            }
            return;
        }
        if (control is not Form and not System.Windows.Forms.Label and not System.Windows.Forms.Button and not CheckBox and not RadioButton) return;
        if (!Localization.ApplyFormattedText(control)) Localization.ApplyText(control);
    }
}

public abstract class AppScreen : UserControl
{
    protected readonly MainForm Main;
    protected readonly Services.AppService Service;
    protected readonly Panel Body;

    protected AppScreen(MainForm main, string title, string subtitle = "")
    {
        Main = main; Service = main.Service;
        Dock = DockStyle.Fill; BackColor = Theme.Canvas;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(24, 20, 24, 12) };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 82)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var header = new Panel { Dock = DockStyle.Fill };
        var titleLabel = Theme.Label(title, 21, true); titleLabel.Location = new Point(0, 0); header.Controls.Add(titleLabel);
        if (!string.IsNullOrWhiteSpace(subtitle)) { var sub = Theme.Label(subtitle, 9, false, Theme.Muted); sub.Location = new Point(1, 39); header.Controls.Add(sub); }
        Body = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        layout.Controls.Add(header, 0, 0); layout.Controls.Add(Body, 0, 1); Controls.Add(layout);
    }

    protected void Error(Exception ex)
    {
        AppLog.Write(ex, "UI operation");
        string message = ex is InvalidOperationException or UnauthorizedAccessException
            ? Localization.TranslateMessage(ex.Message)
            : "The operation could not be completed. Please try again. Diagnostic details were saved locally.";
        MessageBox.Show(this, message, Localization.Translate("TechHub"), MessageBoxButtons.OK, ex is InvalidOperationException or UnauthorizedAccessException ? MessageBoxIcon.Warning : MessageBoxIcon.Error);
    }
    protected void Notice(string text) => MessageBox.Show(this, Localization.Translate(text), Localization.Translate("TechHub"), MessageBoxButtons.OK, MessageBoxIcon.Information);

    protected bool Confirm(string text) => MessageBox.Show(this, Localization.Translate(text), Localization.Translate("Confirm"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    protected async Task RunBusyAsync(Button button, Action action)
    {
        if (!button.Enabled || button.IsDisposed) return;
        button.Enabled = false;
        bool oldWaitCursor = UseWaitCursor;
        UseWaitCursor = true;
        try { await Task.Yield(); action(); }
        finally { if (!IsDisposed) UseWaitCursor = oldWaitCursor; if (!button.IsDisposed) button.Enabled = true; }
    }

    protected async Task RunBusyAsync(Button button, Func<Task> action)
    {
        if (!button.Enabled || button.IsDisposed) return;
        button.Enabled = false;
        bool oldWaitCursor = UseWaitCursor;
        UseWaitCursor = true;
        try { await action(); }
        finally { if (!IsDisposed) UseWaitCursor = oldWaitCursor; if (!button.IsDisposed) button.Enabled = true; }
    }
}
