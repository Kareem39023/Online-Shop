using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using MyForm.Data;
using MyForm.Helpers;
using MyForm.Services;
using MyForm.UserControls;

namespace MyForm.Validation;

internal static class OrderDesktopTests
{
    internal static void Run(Action<bool, string> check, string root)
    {
        string? previous = Environment.GetEnvironmentVariable("TECHHUB_DATABASE_PATH");
        var context = SynchronizationContext.Current;
        bool crossThread = Control.CheckForIllegalCrossThreadCalls;
        Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", Path.Combine(root, "desktop-orders.db"));
        try
        {
            Control.CheckForIllegalCrossThreadCalls = true;
            SqliteDatabase.Initialize();
            var setup = new AppService();
            var admin = setup.CreateInitialAdmin("Test Manager", "admin@desktop.test", "01000000800", "TestPass123");
            var customer = setup.Register("Test Customer", "buyer@desktop.test", "01000000801", "TestPass123", "Test address");
            var order = setup.Checkout(customer, [new CartLine(setup.Products().First(), 1)], customer.Phone, "Test address", "Cash on delivery");
            using var manager = new MainForm();
            using var buyer = new MainForm();
            manager.Show(); buyer.Show();
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            manager.ApplyPreferences(ThemeMode.Light, "en", false);
            manager.SignIn(manager.Service.Login(admin.Email, "TestPass123")!);
            buyer.SignIn(buyer.Service.Login(customer.Email, "TestPass123")!);
            Button FindButton(Control parent, string name) => Descendants(parent).OfType<Button>().First(b => b.Text == name);
            FindButton(manager, "Tracking server").PerformClick();
            var page = Descendants(manager).OfType<TrackingControl>().Single();
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Descendants(page).OfType<NumericUpDown>().Single().Value = port;
            FindButton(page, "Start server").PerformClick();
            Wait(() => Descendants(page).OfType<Label>().Any(l => l.Text == "Listening"));
            buyer.ShowTracking(order.Number);
            var client = Descendants(buyer).OfType<TrackingControl>().Single();
            Descendants(client).OfType<NumericUpDown>().Single().Value = port;
            FindButton(client, "Connect").PerformClick();
            var send = FindButton(client, "Request status");
            Wait(() => send.Enabled);
            send.PerformClick();
            Wait(() => Descendants(client).OfType<ListBox>().Any(l => l.Items.Cast<string>().Any(s => s.Contains(order.Number + " | Pending"))));
            check(true, "WinForms server and client buttons exchange a real order status with cross-thread checks enabled");
            FindButton(page, "Stop server").PerformClick();
            Wait(() => FindButton(client, "Connect").Enabled && FindButton(page, "Start server").Enabled);
            check(!send.Enabled, "Server stop restores both WinForms interfaces after remote disconnect");
            FindButton(manager, "Order report").PerformClick();
            var report = Descendants(manager).OfType<OrderReportControl>().Single();
            string path = Path.Combine(root, "desktop-export.csv");
            Task export = report.ExportAsync(path);
            FindButton(report, "Cancel export").PerformClick();
            Wait(() => export.IsCompleted);
            check(FindButton(report, "Export orders CSV").Enabled && !FindButton(report, "Cancel export").Enabled,
                "Order report controls return to ready after an export operation");
            Task retry = report.ExportAsync(path);
            Wait(() => retry.IsCompleted);
            check(File.Exists(path) && Descendants(report).OfType<ProgressBar>().Single().Value == 100,
                "WinForms export can be restarted and displays completed progress");
            manager.ApplyPreferences(ThemeMode.Dark, "ar", false);
            check(Descendants(report).OfType<Label>().Any(l => l.Text.Contains("تم تصدير")), "Completed report status translates into Arabic with its row count");
            manager.ApplyPreferences(ThemeMode.Light, "en", false);
        }
        finally
        {
            Control.CheckForIllegalCrossThreadCalls = crossThread;
            SynchronizationContext.SetSynchronizationContext(context);
            Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", previous);
        }
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (Control descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void Wait(Func<bool> complete)
    {
        var elapsed = Stopwatch.StartNew();
        var context = SynchronizationContext.Current;
        while (!complete())
        {
            if (elapsed.Elapsed > TimeSpan.FromSeconds(12)) throw new TimeoutException("Desktop tracking or export did not complete.");
            Application.DoEvents();
            SynchronizationContext.SetSynchronizationContext(context);
            Thread.Sleep(2);
        }
    }
}
