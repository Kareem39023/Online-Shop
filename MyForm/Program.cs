namespace MyForm;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].Equals("--self-test", StringComparison.OrdinalIgnoreCase))
            return Validation.SelfTest.Run(args.Skip(1).FirstOrDefault());
        if (args.Length == 2 && args[0].Equals("--create-demo-accounts", StringComparison.OrdinalIgnoreCase))
            return DemoAccountBootstrap.Run(args[1]);
        if (args.Length == 4 && args[0].Equals("--check-demo-accounts", StringComparison.OrdinalIgnoreCase))
            return DemoAccountBootstrap.Verify(args[1], args[2], args[3]);
        if (args.Length == 2 && args[0].Equals("--admin-preview", StringComparison.OrdinalIgnoreCase))
        {
            string databasePath = Path.GetFullPath(args[1]);
            string? demoDirectory = Path.GetDirectoryName(databasePath);
            string? previewDirectory = demoDirectory is null ? null : Path.GetDirectoryName(demoDirectory);
            if (demoDirectory is null || previewDirectory is null ||
                !Path.GetFileName(demoDirectory).Equals("TechHub-Demo", StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(previewDirectory).Equals("Admin-Preview", StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(databasePath).Equals("techhub.db", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(databasePath))
            {
                Console.Error.WriteLine("The admin preview database is missing or is outside TestData/Admin-Preview/TechHub-Demo.");
                return 2;
            }
            Environment.SetEnvironmentVariable("TECHHUB_DATABASE_PATH", databasePath);
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }
}
