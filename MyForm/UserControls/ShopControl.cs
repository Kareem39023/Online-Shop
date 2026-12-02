using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;

namespace MyForm.UserControls;

public sealed class ShopControl : AppScreen
{
    private readonly System.Windows.Forms.Timer productSearchTimer = new() { Interval = 250 };
    private readonly FlowLayoutPanel products = new() { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true, Padding = new Padding(4) };
    private readonly FlowLayoutPanel cartItems = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
    private readonly Dictionary<int, CartLine> cart = [];
    private readonly Label totalLabel = Theme.Label("Subtotal: 0.00 EGP", 11, true);
    private readonly TextBox phone;
    private readonly TextBox address;
    private readonly ComboBox payment = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250 };
    private readonly TextBox search = Theme.Input("Search products...");
    private readonly ComboBox category = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    private readonly decimal shippingFee;
    private readonly decimal freeShippingOver;
    private int productRequest;

    public ShopControl(MainForm main) : base(main, "Shop", "Find something useful for your setup.")
    {
        var storeSettings = Service.Settings(); shippingFee = storeSettings.ShippingFee; freeShippingOver = storeSettings.FreeShippingOver;
        phone = Theme.Input("Phone number"); phone.Text = Main.CurrentUser?.Phone ?? ""; phone.Width = 245;
        address = Theme.Input("Delivery address"); address.Text = Main.CurrentUser is null ? "" : Service.PrimaryAddress(Main.CurrentUser); address.Width = 245;
        phone.MaxLength = 24; address.MaxLength = 500;
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(0, 0, 0, 8) };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65)); split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 190)); left.RowStyles.Add(new RowStyle(SizeType.Absolute, 88)); left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var hero = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 12), BackgroundImageLayout = ImageLayout.Stretch, BackColor = Theme.Navy, Padding = new Padding(22) };
        var banner = Service.Banners(activeOnly: true).FirstOrDefault();
        hero.BackgroundImage = ImageStorage.Load(banner?.ImagePath ?? "Resources/Images/hero.png");
        hero.Controls.Add(new Label { Text = banner?.Title ?? "A better everyday setup", AutoSize = true, ForeColor = Theme.Navy, Font = new Font("Segoe UI", 19, FontStyle.Bold), Location = new Point(18, 28) });
        hero.Controls.Add(new Label { Text = banner?.Subtitle ?? "Useful tech, thoughtfully chosen.", AutoSize = true, ForeColor = Theme.NavyLight, Font = new Font("Segoe UI", 10), Location = new Point(20, 65) });
        var filters = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, FlowDirection = FlowDirection.LeftToRight };
        search.Width = 270; search.MaxLength = 120; search.TextChanged += (_, _) => ScheduleProductRefresh();
        productSearchTimer.Tick += (_, _) => { productSearchTimer.Stop(); RefreshProducts(); };
        category.Width = 190;
        void ResizeFilters(object? _, EventArgs __) => search.Width = Math.Clamp(left.ClientSize.Width - category.Width - 36, 170, 350);
        left.SizeChanged += ResizeFilters;
        category.Items.Add(new CategoryChoice(0, "All categories"));
        Localization.RegisterLocalizedItems(category, "All categories");
        foreach (var c in Service.Categories()) category.Items.Add(new CategoryChoice(c.Id, c.Name));
        category.SelectedIndex = 0; category.SelectedIndexChanged += (_, _) => ScheduleProductRefresh();
        filters.Controls.Add(search); filters.Controls.Add(category);
        left.Controls.Add(hero, 0, 0); left.Controls.Add(filters, 0, 1); left.Controls.Add(products, 0, 2);

        var cartPanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16), Margin = new Padding(14, 0, 0, 0) };
        var cartLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, GrowStyle = TableLayoutPanelGrowStyle.FixedSize };
        cartLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        cartLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        cartLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 14));
        cartLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 9));
        cartLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 10));
        cartLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 8));
        cartLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 11));
        var title = Theme.Label("Your cart", 15, true); cartLayout.Controls.Add(title, 0, 0); cartLayout.Controls.Add(cartItems, 0, 1);
        totalLabel.AutoSize = false; totalLabel.Dock = DockStyle.Fill; totalLabel.TextAlign = ContentAlignment.MiddleLeft;
        cartLayout.Controls.Add(totalLabel, 0, 2); phone.Dock = address.Dock = DockStyle.Fill;
        cartLayout.Controls.Add(phone, 0, 3); cartLayout.Controls.Add(address, 0, 4);
        payment.Items.AddRange(["Cash on delivery"]); Localization.RegisterLocalizedItems(payment, "Cash on delivery"); payment.SelectedIndex = 0; payment.Dock = DockStyle.Fill; cartLayout.Controls.Add(payment, 0, 5);
        var checkout = Theme.Button("Place order", true, 260); checkout.Dock = DockStyle.Fill; checkout.Click += async (_, _) => await RunBusyAsync(checkout, PlaceOrderAsync); cartLayout.Controls.Add(checkout, 0, 6);
        cartPanel.Controls.Add(cartLayout);
        split.Controls.Add(left, 0, 0); split.Controls.Add(cartPanel, 1, 0); Body.Controls.Add(split);
        ResizeFilters(this, EventArgs.Empty); ScheduleProductRefresh(); RefreshCart();
        Disposed += (_, _) => { productSearchTimer.Stop(); productSearchTimer.Dispose(); };
    }

    private void ScheduleProductRefresh()
    {
        Interlocked.Increment(ref productRequest);
        productSearchTimer.Stop();
        productSearchTimer.Start();
    }

    private async void RefreshProducts()
    {
        if (products.IsDisposed) return;
        int request = Volatile.Read(ref productRequest);
        string query = search.Text.Trim();
        int categoryId = (category.SelectedItem as CategoryChoice)?.Id ?? 0;
        List<Product> matches;
        try { matches = await Task.Run(() => Service.Products(query, categoryId)); }
        catch (Exception ex) { if (!IsDisposed && request == Volatile.Read(ref productRequest)) Error(ex); return; }
        if (IsDisposed || products.IsDisposed || request != Volatile.Read(ref productRequest)) return;

        products.SuspendLayout();
        foreach (Control control in products.Controls.Cast<Control>().ToArray())
        {
            foreach (var picture in control.Controls.OfType<PictureBox>()) { picture.Image?.Dispose(); picture.Image = null; }
            control.Dispose();
        }
        products.Controls.Clear();
        foreach (var product in matches)
        {
            var card = new Panel { Width = 246, Height = 235, BackColor = Color.White, Margin = new Padding(0, 0, 14, 14), Padding = new Padding(14), BorderStyle = BorderStyle.FixedSingle };
            var image = new PictureBox { Width = 216, Height = 92, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.Canvas, Location = new Point(14, 14) };
            image.Image = ImageStorage.LoadProduct(product.Name, product.ImagePath);
            var name = new Label { Text = product.Name, Font = new Font("Segoe UI", 10, FontStyle.Bold), ForeColor = Theme.Text, AutoEllipsis = true, Location = new Point(14, 114), Size = new Size(216, 24) };
            var details = new Label { Font = new Font("Segoe UI", 8.5F), ForeColor = Theme.Muted, Location = new Point(14, 140), Size = new Size(216, 20) };
            Localization.SetFormattedText(details, product.Stock > 0 ? "{0:N2} EGP · {1} in stock" : "{0:N2} EGP · out of stock", product.Price, product.Stock);
            var add = Theme.Button("Add to cart", true, 216); add.Location = new Point(14, 174); add.Click += (_, _) => Add(product);
            card.Controls.AddRange([image, name, details, add]); products.Controls.Add(card);
        }
        if (products.Controls.Count == 0) products.Controls.Add(Theme.Label("No products matched your search.", 11, false, Theme.Muted));
        products.ResumeLayout();
    }

    private void Add(Product product)
    {
        int count = cart.TryGetValue(product.Id, out var line) ? line.Quantity + 1 : 1;
        if (count > product.Stock) { Notice(Localization.Format("Not enough stock for {0}.", product.Name)); return; }
        cart[product.Id] = new CartLine(product, count); RefreshCart();
    }

    private void RefreshCart()
    {
        foreach (Control control in cartItems.Controls.Cast<Control>().ToArray()) control.Dispose();
        cartItems.Controls.Clear();
        if (cart.Count == 0)
            cartItems.Controls.Add(new Label
            {
                Text = "Your cart is empty\n\nChoose a product and tap Add to cart.", AutoSize = false,
                Width = 250, Height = 108, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted,
                Font = new Font("Segoe UI", 10), BackColor = Theme.Canvas, Margin = new Padding(0, 10, 0, 10)
            });
        foreach (var pair in cart.ToArray())
        {
            var line = pair.Value;
            var row = new FlowLayoutPanel { Width = 292, Height = 54, WrapContents = false, Margin = new Padding(0, 4, 0, 6), BackColor = Theme.Canvas, Padding = new Padding(8) };
            row.Controls.Add(new Label { Text = $"{line.Product.Name}\n{line.Quantity} × {line.Product.Price:N2}", AutoSize = false, Width = 180, Height = 40, Font = new Font("Segoe UI", 8.5F), ForeColor = Theme.Text });
            var remove = Theme.Button("−", false, 36); remove.Height = 34; remove.Click += (_, _) => { if (line.Quantity <= 1) cart.Remove(pair.Key); else cart[pair.Key] = line with { Quantity = line.Quantity - 1 }; RefreshCart(); };
            remove.AccessibleName = Localization.Translate("Remove one item");
            Localization.RememberAccessibleName(remove, "Remove one item");
            row.Controls.Add(remove); cartItems.Controls.Add(row);
        }
        decimal subtotal = cart.Values.Sum(x => x.Product.Price * x.Quantity);
        decimal delivery = subtotal >= freeShippingOver ? 0 : shippingFee;
        if (delivery == 0)
            Localization.SetFormattedText(totalLabel, "Subtotal: {0:N2} EGP | Delivery: Free | Total: {1:N2} EGP", subtotal, subtotal + delivery);
        else
            Localization.SetFormattedText(totalLabel, "Subtotal: {0:N2} EGP | Delivery: {1:N2} EGP | Total: {2:N2} EGP", subtotal, delivery, subtotal + delivery);
    }

    private async Task PlaceOrderAsync()
    {
        try
        {
            var actor = Main.CurrentUser!;
            CartLine[] cartSnapshot = cart.Values.ToArray();
            string phoneValue = phone.Text; string addressValue = address.Text;
            string paymentValue = payment.SelectedItem?.ToString() ?? "Cash on delivery";
            var order = await Task.Run(() => Service.Checkout(actor, cartSnapshot, phoneValue, addressValue, paymentValue));
            cart.Clear(); RefreshCart(); ScheduleProductRefresh();
            bool mailed = await new EmailNotifications(Service).SendOrderPlacedAsync(order);
            Notice(Localization.Format("Order {0} was placed. Total: {1:N2} EGP.", order.Number, order.Total) +
                " " + Localization.Translate(mailed ? "A confirmation email was sent." : "Email confirmation is unavailable until the local mail service is configured."));
            Main.ShowOrders();
        }
        catch (Exception ex) { Error(ex); }
    }

    private sealed record CategoryChoice(int Id, string Name) { public override string ToString() => Name; }
}
