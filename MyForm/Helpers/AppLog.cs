namespace MyForm.Helpers;

public static class AppLog
{
    private static readonly object Gate = new();

    public static void Write(Exception exception, string operation)
    {
        try
        {
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TechHub", "Logs");
            Directory.CreateDirectory(directory);
            string line = $"{DateTimeOffset.Now:O}\t{operation}\t{exception.GetType().FullName}\t{exception.Source}\t{exception.StackTrace?.Replace(Environment.NewLine, " | ")}";
            lock (Gate) File.AppendAllText(Path.Combine(directory, "application.log"), line + Environment.NewLine);
        }
        catch
        {
            // Diagnostics must never prevent the storefront from opening or responding.
        }
    }
}
