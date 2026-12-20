namespace EngineHealth.App.Ui;

/// <summary>The app logo, loaded once from the icon embedded in the exe, for every window's title bar.</summary>
internal static class AppIcon
{
    private static readonly Lazy<Icon?> Shared = new(() =>
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("app.ico");
        return stream is null ? null : new Icon(stream);
    });

    public static Icon? Value => Shared.Value;
}
