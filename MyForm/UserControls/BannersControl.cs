using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;

namespace MyForm.UserControls;

public sealed class BannersControl : AppScreen
{
    private readonly DataGridView grid = new();
    private readonly TextBox title = Theme.Input("Banner title");
    private readonly TextBox subtitle = Theme.Input("Short subtitle");
    private readonly CheckBox active = new() { Text = "Show this banner in the shop", Checked = true, AutoSize = true };
    private readonly PictureBox preview = new() { Width = 360, Height = 160, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Canvas };
    private string imagePath = "Resources/Images/hero.png";
    private int selectedId;

    public BannersControl(MainForm main) : base(main, "Storefront banners", "Manage the promotion and artwork shown above the product catalog.")
    {
        title.MaxLength = 160; subtitle.MaxLength = 300;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(0, 0, 0, 8) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
        grid.Dock = DockStyle.Fill; grid.ReadOnly = true; grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false; grid.AutoGenerateColumns = false;
        grid.AccessibleName = "Banners table"; grid.MultiSelect = false; grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.RowHeadersVisible = false; grid.BackgroundColor = Color.White; grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false; grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.NavyLight; grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", DataPropertyName = "Id", Visible = false });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Title", DataPropertyName = "Title", Width = 190 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Subtitle", DataPropertyName = "Subtitle", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Live", DataPropertyName = "Active", Width = 60 });
        Theme.AddGridEmptyState(grid);
        grid.SelectionChanged += (_, _) => LoadSelected(); layout.Controls.Add(grid, 0, 0);

        var editor = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Color.White, Padding = new Padding(18), Margin = new Padding(14, 0, 0, 0) };
        editor.Controls.Add(Theme.Label("Banner content", 14, true)); AddField(editor, "Title", title); AddField(editor, "Subtitle", subtitle); editor.Controls.Add(preview); editor.Controls.Add(active);
        var choose = Theme.Button("Choose banner image", false, 320); choose.Click += (_, _) => ChooseImage(); editor.Controls.Add(choose);
        var save = Theme.Button("Save banner", true, 320); save.Click += async (_, _) => await RunBusyAsync(save, Save); editor.Controls.Add(save);
        var fresh = Theme.Button("New banner", false, 155); fresh.Click += (_, _) => Clear(); editor.Controls.Add(fresh);
        var delete = Theme.Button("Delete banner", false, 155); delete.Click += async (_, _) => await RunBusyAsync(delete, Delete); editor.Controls.Add(delete);
        layout.Controls.Add(editor, 1, 0); Body.Controls.Add(layout); RefreshBanners(); Clear();
    }

    private static void AddField(FlowLayoutPanel panel, string label, Control control)
    {
        var field = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Width = 380, Height = control.Height + 30 };
        field.Controls.Add(Theme.Label(label, 8, true, Theme.Muted)); field.Controls.Add(control); panel.Controls.Add(field);
    }
    private void RefreshBanners() => grid.DataSource = Service.Banners(actor: Main.CurrentUser!);
    private void LoadSelected()
    {
        if (grid.CurrentRow?.DataBoundItem is not Banner banner) return;
        selectedId = banner.Id; title.Text = banner.Title; subtitle.Text = banner.Subtitle; active.Checked = banner.Active; imagePath = banner.ImagePath;
        preview.Image?.Dispose(); preview.Image = ImageStorage.Load(imagePath);
    }
    private void ChooseImage()
    {
        using var dialog = new OpenFileDialog { Filter = "Banner images|*.jpg;*.jpeg;*.png", Title = "Choose banner artwork" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { imagePath = Service.SaveBannerImage(dialog.FileName, Main.CurrentUser!); preview.Image?.Dispose(); preview.Image = ImageStorage.Load(imagePath); }
        catch (Exception ex) { Error(ex); }
    }
    private void Save()
    {
        try { Service.SaveBanner(new Banner { Id = selectedId, Title = title.Text, Subtitle = subtitle.Text, ImagePath = imagePath, Active = active.Checked }, Main.CurrentUser!); RefreshBanners(); Clear(); }
        catch (Exception ex) { Error(ex); }
    }
    private void Delete()
    {
        if (selectedId == 0) { Notice("Select a banner first."); return; }
        if (!Confirm("Delete this banner?")) return;
        try { Service.DeleteBanner(selectedId, Main.CurrentUser!); RefreshBanners(); Clear(); } catch (Exception ex) { Error(ex); }
    }
    private void Clear()
    {
        selectedId = 0; grid.CurrentCell = null; grid.ClearSelection(); title.Clear(); subtitle.Clear(); active.Checked = true;
        imagePath = "Resources/Images/hero.png"; preview.Image?.Dispose(); preview.Image = ImageStorage.Load(imagePath);
    }
}
