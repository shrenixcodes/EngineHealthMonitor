namespace EngineHealth.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // Surface UI-thread exceptions as a dialog instead of tearing the app down.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => MessageBox.Show(
            $"Something went wrong.\n\n{e.Exception.Message}", "Engine Health Monitor", MessageBoxButtons.OK, MessageBoxIcon.Error);

        // A CSV path on the command line (or a file dropped on the exe) is opened at startup.
        Application.Run(new MainForm(args.FirstOrDefault(File.Exists)));
    }
}
