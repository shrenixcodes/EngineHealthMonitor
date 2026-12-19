namespace EngineHealth.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // A CSV path on the command line (or a file dropped on the exe) is opened at startup.
        Application.Run(new MainForm(args.FirstOrDefault(File.Exists)));
    }
}
