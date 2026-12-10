using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;

namespace MyForm.UserControls;

public sealed class AdminCatalogControl : AppScreen
{
    private readonly DataGridView grid = new();
    private readonly TextBox name = Theme.Input("Product name");
    private readonly TextBox description = Theme.Input("Product description");
    private readonly NumericUpDown price = new() { DecimalPlaces = 2, Maximum = 1000000, Minimum = 0, Width = 170, ThousandsSeparator = true };
    private readonly NumericUpDown stock = new() { Maximum = 1000000, Minimum = 0, Width = 170 };
    private readonly ComboBox category = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
    private readonly TextBox newCategory = Theme.Input("New category name");
    private readonly CheckBox active = new() { Text = "Available in the store", Checked = true, AutoSize = true };
    private readonly PictureBox preview = new() { Width = 250, Height = 150, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Canvas };
    private string imagePath = "";
    private int selectedId;
    private int refreshVersion;

    public AdminCatalogControl(MainForm main) : base(main, "Catalog", "Add products, update pricing and stock, or retire a discontinued listing.")
    {
        name.MaxLength = 160; description.MaxLength = 2000; newCategory.MaxLength = 100;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(0, 0, 0, 8) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 63)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 37));
        SetupGrid(); grid.SelectionChanged += (_, _) => LoadSelected(); layout.Controls.Add(grid, 0, 0);

        var editor = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Color.White, Padding = new Padding(17), Margin = new Padding(14, 0, 0, 0) };
        editor.Controls.Add(Theme.Label("Product details", 14, true));
        RefreshCategories();
        AddField(editor, "Name", name); AddField(editor, "Category", category); AddField(editor, "Price in EGP", price); AddField(editor, "Stock", stock); AddField(editor, "Short description", description);
        editor.Controls.Add(Theme.Label("Product image", 8, true, Theme.Muted)); editor.Controls.Add(preview);
        editor.Controls.Add(active);
        var imageButton = Theme.Button("Choose product image", false, 250); imageButton.Click += (_, _) => ChooseImage(); editor.Controls.Add(imageButton);
        var save = Theme.Button("Save product", true, 250); save.Click += async (_, _) => await RunBusyAsync(save, Save); editor.Controls.Add(save);
        var reset = Theme.Button("New product", false, 250); reset.Click += (_, _) => Clear(); editor.Controls.Add(reset);
        var remove = Theme.Button("Remove / archive", false, 250); remove.Click += async (_, _) => await RunBusyAsync(remove, Delete); editor.Controls.Add(remove);
        AddField(editor, "Create or rename category", newCategory);
        var newCategoryButton = Theme.Button("New category", false, 120); newCategoryButton.Click += (_, _) => { category.SelectedIndex = -1; newCategory.Clear(); }; editor.Controls.Add(newCategoryButton);
        var addCategory = Theme.Button("Save category", false, 250); addCategory.Click += async (_, _) => await RunBusyAsync(addCategory, SaveCategory); editor.Controls.Add(addCategory);
        var removeCategory = Theme.Button("Delete empty category", false, 250); removeCategory.Click += async (_, _) => await RunBusyAsync(removeCategory, DeleteCategory); editor.Controls.Add(removeCategory);
        layout.Controls.Add(editor, 1, 0); Body.Controls.Add(layout); RefreshProducts();
    }

    private static void AddField(FlowLayoutPanel parent, string label, Control control)
    {
        var group = new FlowLayoutPanel { Width = 295, Height = control.Height + 30, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0, 0, 0, 5) };
        group.Controls.Add(Theme.Label(label, 8, true, Theme.Muted)); group.Controls.Add(control); parent.Controls.Add(group);
    }
    private void SetupGrid()
    {
        grid.AccessibleName = "Products table";
        grid.Dock = DockStyle.Fill; grid.ReadOnly = true; grid.AllowUserToAddRows = false; grid.AllowUserToDeleteRows = false; grid.AutoGenerateColumns = false;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; grid.MultiSelect = false; grid.RowHeadersVisible = false; grid.BackgroundColor = Color.White; grid.BorderStyle = BorderStyle.None;
        grid.EnableHeadersVisualStyles = false; grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.NavyLight; grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White; grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9, FontStyle.Bold);
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Id", DataPropertyName = "Id", Visible = false });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Product", DataPropertyName = "Name", Width = 220 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Category", HeaderText = "Category", Width = 130 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Price", DataPropertyName = "Price", Width = 100, DefaultCellStyle = { Format = "N2" } });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Stock", DataPropertyName = "Stock", Width = 70 });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Live", DataPropertyName = "Active", Width = 55 });
        Theme.AddGridEmptyState(grid);
    }
    private async void RefreshProducts()
    {
        int version = ++refreshVersion;
        var actor = Main.CurrentUser!;
        try
        {
            var data = await Task.Run(() => (
                Categories: Service.Categories().ToDictionary(x => x.Id, x => x.Name),
                Products: Service.Products(includeInactive: true, actor: actor)));
            if (IsDisposed || version != refreshVersion) return;
            grid.DataSource = data.Products;
            foreach (DataGridViewRow row in grid.Rows)
                if (row.DataBoundItem is Product p) row.Cells["Category"].Value = data.Categories.GetValueOrDefault(p.CategoryId, "—");
        }
        catch (Exception ex) { if (!IsDisposed && version == refreshVersion) Error(ex); }
    }
    private void RefreshCategories()
    {
        int? previous = (category.SelectedItem as Category)?.Id;
        category.Items.Clear(); foreach (var item in Service.Categories()) category.Items.Add(item);
        int index = previous.HasValue ? Enumerable.Range(0, category.Items.Count).FirstOrDefault(i => category.Items[i] is Category item && item.Id == previous.Value, -1) : -1;
        if (index < 0 && category.Items.Count > 0) index = 0;
        category.SelectedIndex = index;
    }
    private void SaveCategory()
    {
        try { Service.SaveCategory(new Category { Id = (category.SelectedItem as Category)?.Id ?? 0, Name = newCategory.Text }, Main.CurrentUser!); newCategory.Clear(); RefreshCategories(); RefreshProducts(); }
        catch (Exception ex) { Error(ex); }
    }
    private void DeleteCategory()
    {
        if (category.SelectedItem is not Category selected) { Notice("Select a category first."); return; }
        if (!Confirm("Delete the empty category?")) return;
        try { Service.DeleteCategory(selected.Id, Main.CurrentUser!); newCategory.Clear(); RefreshCategories(); RefreshProducts(); } catch (Exception ex) { Error(ex); }
    }
    private void LoadSelected()
    {
        if (grid.CurrentRow?.DataBoundItem is not Product p) return;
        selectedId = p.Id; name.Text = p.Name; description.Text = p.Description; price.Value = Math.Clamp(p.Price, price.Minimum, price.Maximum); stock.Value = Math.Clamp(p.Stock, 0, stock.Maximum); active.Checked = p.Active; imagePath = p.ImagePath;
        preview.Image?.Dispose(); preview.Image = ImageStorage.Load(imagePath);
        for (int i = 0; i < category.Items.Count; i++) if (category.Items[i] is Category c && c.Id == p.CategoryId) category.SelectedIndex = i;
    }
    private void ChooseImage()
    {
        using var dialog = new OpenFileDialog { Filter = "Product images|*.jpg;*.jpeg;*.png", Title = "Choose a product image" };
        if (dialog.ShowDialog(this) == DialogResult.OK) try { imagePath = Service.SaveProductImage(dialog.FileName, Main.CurrentUser!); preview.Image?.Dispose(); preview.Image = ImageStorage.Load(imagePath); } catch (Exception ex) { Error(ex); }
    }
    private void Save()
    {
        try
        {
            if (category.SelectedItem is not Category c) throw new InvalidOperationException("Add a category before saving products.");
            Service.SaveProduct(new Product { Id = selectedId, Name = name.Text, Description = description.Text, Price = price.Value, Stock = (int)stock.Value, CategoryId = c.Id, Active = active.Checked, ImagePath = imagePath }, Main.CurrentUser!);
            RefreshProducts(); Clear();
        }
        catch (Exception ex) { Error(ex); }
    }
    private void Delete()
    {
        if (selectedId == 0) { Notice("Select a product first."); return; }
        if (!Confirm("Remove this product? Products with order history will be archived.")) return;
        try { Service.DeleteProduct(selectedId, Main.CurrentUser!); RefreshProducts(); Clear(); } catch (Exception ex) { Error(ex); }
    }
    private void Clear() { selectedId = 0; grid.CurrentCell = null; grid.ClearSelection(); preview.Image?.Dispose(); preview.Image = null; name.Clear(); description.Clear(); price.Value = 0; stock.Value = 0; active.Checked = true; imagePath = ""; }
}
