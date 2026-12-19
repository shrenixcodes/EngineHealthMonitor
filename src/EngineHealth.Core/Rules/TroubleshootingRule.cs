using System.Text.Json;
using System.Text.Json.Serialization;
using EngineHealth.Core.Models;

namespace EngineHealth.Core.Rules;

public enum Direction
{
    High,
    Low,
    Normal,
    Rising,
    Falling,
    Spike,
    IsolatedSpike,
}

/// <summary>One condition of a rule. A null <see cref="Sensor"/> means "any monitored sensor".</summary>
public sealed record RuleCondition(Sensor? Sensor, Direction Direction)
{
    public override string ToString() => $"{Sensor?.DisplayName() ?? "Any sensor"} {Direction}";
}

/// <summary>A rule matches when all of its conditions hold (logical AND).</summary>
public sealed record TroubleshootingRule(
    string Id,
    string Title,
    IReadOnlyList<RuleCondition> Conditions,
    string LikelyCause,
    IReadOnlyList<string> Checks,
    Severity Severity);

public sealed class RuleSet(IReadOnlyList<TroubleshootingRule> rules)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public IReadOnlyList<TroubleshootingRule> Rules { get; } = rules;

    public static RuleSet Load(string path) => Parse(File.ReadAllText(path));

    public static RuleSet Parse(string json)
    {
        RuleFile file;
        try
        {
            file = JsonSerializer.Deserialize<RuleFile>(json, JsonOptions) ?? throw new InvalidDataException("Rules file is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Rules file is not valid: {ex.Message}", ex);
        }

        var rules = new List<TroubleshootingRule>();
        foreach (var dto in file.Rules ?? [])
        {
            var id = string.IsNullOrWhiteSpace(dto.Id) ? throw new InvalidDataException("A rule is missing its id.") : dto.Id;
            if (dto.Conditions is not { Count: > 0 })
            {
                throw new InvalidDataException($"Rule {id} has no conditions.");
            }

            var conditions = dto.Conditions.Select(c => new RuleCondition(ParseSensor(id, c.Sensor), c.Direction)).ToList();
            rules.Add(new TroubleshootingRule(
                id,
                dto.Title ?? id,
                conditions,
                dto.LikelyCause ?? throw new InvalidDataException($"Rule {id} is missing likelyCause."),
                dto.Checks ?? [],
                dto.Severity));
        }

        return new RuleSet(rules);
    }

    private static Sensor? ParseSensor(string ruleId, string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text is "*" || text.Equals("any", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return Enum.TryParse<Sensor>(text, ignoreCase: true, out var sensor)
            ? sensor
            : throw new InvalidDataException($"Rule {ruleId} uses unknown sensor '{text}'.");
    }

    // Shape of rules/troubleshooting.json.
    private sealed record RuleFile(List<RuleDto>? Rules);

    private sealed record RuleDto(
        string? Id,
        string? Title,
        List<ConditionDto>? Conditions,
        string? LikelyCause,
        List<string>? Checks,
        Severity Severity = Severity.Warning);

    private sealed record ConditionDto(string? Sensor, Direction Direction);
}
