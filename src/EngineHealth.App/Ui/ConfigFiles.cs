using EngineHealth.Core.Configuration;
using EngineHealth.Core.Rules;

namespace EngineHealth.App.Ui;

/// <summary>
/// Loads the editable JSON config from the <c>rules</c> folder next to the exe, falling back to the
/// copies embedded in the exe. Read on every analysis, so edits apply on the next reload.
/// </summary>
internal static class ConfigFiles
{
    public static string RulesDirectory => Path.Combine(AppContext.BaseDirectory, "rules");

    public static SensorLimits LoadLimits() => SensorLimits.Parse(Read("sensor-limits.json"));

    public static RuleSet LoadRules() => RuleSet.Parse(Read("troubleshooting.json"));

    private static string Read(string fileName)
    {
        var path = Path.Combine(RulesDirectory, fileName);
        if (File.Exists(path))
        {
            return File.ReadAllText(path);
        }

        using var stream = typeof(ConfigFiles).Assembly.GetManifestResourceStream($"rules.{fileName}")
            ?? throw new FileNotFoundException($"Configuration file '{fileName}' was not found.", path);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
