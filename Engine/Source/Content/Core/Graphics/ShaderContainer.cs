using System.Text;

namespace Virgo.Core.Graphics;

public enum ShaderStageKind
{
    Vertex,
    Fragment,
    Compute
}

public enum ShaderTargetLanguage
{
    Glsl,
    Hlsl,
    SpirV
}

/// <summary>One stage/language block inside a <c>.vgsh</c> shader container.</summary>
public sealed record ShaderStage(ShaderStageKind Stage, ShaderTargetLanguage Language, string Source)
{
    public string StageKeyword => Stage switch
    {
        ShaderStageKind.Vertex => "vertex",
        ShaderStageKind.Fragment => "fragment",
        ShaderStageKind.Compute => "compute",
        _ => throw new ArgumentOutOfRangeException(nameof(Stage))
    };

    public string LanguageKeyword => Language switch
    {
        ShaderTargetLanguage.Glsl => "glsl",
        ShaderTargetLanguage.Hlsl => "hlsl",
        ShaderTargetLanguage.SpirV => "spirv",
        _ => throw new ArgumentOutOfRangeException(nameof(Language))
    };
}

/// <summary>
/// Parsed <c>.vgsh</c> container: one program holding every stage and target language.
/// See <c>Docs/ShaderFormat.md</c> for the file grammar.
/// </summary>
public sealed class ShaderContainer
{
    public const string Extension = ".vgsh";

    private readonly Dictionary<(ShaderStageKind Stage, ShaderTargetLanguage Language), ShaderStage> _stages = [];

    private ShaderContainer(string name, string version, IReadOnlyList<ShaderStage> stages)
    {
        Name = name;
        Version = version;
        Stages = stages;
        foreach (var stage in stages) _stages[(stage.Stage, stage.Language)] = stage;
    }

    public string Name { get; }
    public string Version { get; }
    public IReadOnlyList<ShaderStage> Stages { get; }
    public int StageCount => Stages.Count;

    public bool HasStage(ShaderStageKind stage, ShaderTargetLanguage language) => _stages.ContainsKey((stage, language));

    public ShaderStage? GetStage(ShaderStageKind stage, ShaderTargetLanguage language) =>
        _stages.GetValueOrDefault((stage, language));

    /// <summary>Returns the source for one stage or throws when the container does not provide it.</summary>
    public string RequireStage(ShaderStageKind stage, ShaderTargetLanguage language) =>
        GetStage(stage, language)?.Source
        ?? throw new InvalidDataException($"Shader container '{Name}' has no {stage}/{language} stage.");

    /// <summary>Parses a container from a project relative or absolute path.</summary>
    public static ShaderContainer Load(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath)) throw new FileNotFoundException($"Shader container not found: {filePath}", filePath);
        return Parse(File.ReadAllText(filePath), Path.GetFileNameWithoutExtension(filePath));
    }

    /// <summary>Parses container text. <paramref name="fallbackName"/> is used when the file omits <c>@shader</c>.</summary>
    public static ShaderContainer Parse(string text, string? fallbackName = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        string name = string.Empty;
        string version = "1.0";
        var stages = new List<ShaderStage>();
        var seen = new HashSet<(ShaderStageKind, ShaderTargetLanguage)>();

        ShaderStageKind currentStage = default;
        ShaderTargetLanguage currentLanguage = default;
        var currentSource = new StringBuilder();
        bool stageOpen = false;

        void FlushCurrent()
        {
            if (!stageOpen) return;
            string source = currentSource.ToString().Trim('\r', '\n');
            if (source.Length == 0)
                throw new InvalidDataException($"Shader container stage {currentStage}/{currentLanguage} is empty.");
            stages.Add(new ShaderStage(currentStage, currentLanguage, source));
            currentSource.Clear();
            stageOpen = false;
        }

        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            string trimmed = line.TrimStart();

            if (!trimmed.StartsWith('@'))
            {
                if (stageOpen) currentSource.Append(line).Append('\n');
                else if (line.Trim().Length != 0)
                    throw new InvalidDataException($"Shader container line {i + 1} appears before any @stage directive: '{line.Trim()}'.");
                continue;
            }

            var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            switch (tokens[0])
            {
                case "@shader":
                    if (stageOpen) throw new InvalidDataException($"Shader container line {i + 1}: @shader must appear before any @stage block.");
                    if (name.Length != 0) throw new InvalidDataException($"Shader container line {i + 1}: duplicate @shader directive.");
                    if (tokens.Length < 2) throw new InvalidDataException($"Shader container line {i + 1}: @shader requires a name.");
                    name = tokens[1];
                    break;

                case "@version":
                    if (stageOpen) throw new InvalidDataException($"Shader container line {i + 1}: @version must appear before any @stage block.");
                    if (tokens.Length < 2) throw new InvalidDataException($"Shader container line {i + 1}: @version requires a value.");
                    version = tokens[1];
                    break;

                case "@stage":
                    if (name.Length == 0 && string.IsNullOrEmpty(fallbackName))
                        throw new InvalidDataException($"Shader container line {i + 1}: @stage appears before @shader.");
                    if (tokens.Length < 3)
                        throw new InvalidDataException($"Shader container line {i + 1}: @stage requires a stage keyword and a language keyword.");

                    FlushCurrent();

                    currentStage = tokens[1].ToLowerInvariant() switch
                    {
                        "vertex" => ShaderStageKind.Vertex,
                        "fragment" => ShaderStageKind.Fragment,
                        "compute" => ShaderStageKind.Compute,
                        var other => throw new InvalidDataException($"Shader container line {i + 1}: unknown stage '{other}'.")
                    };

                    currentLanguage = tokens[2].ToLowerInvariant() switch
                    {
                        "glsl" => ShaderTargetLanguage.Glsl,
                        "hlsl" => ShaderTargetLanguage.Hlsl,
                        "spirv" => ShaderTargetLanguage.SpirV,
                        var other => throw new InvalidDataException($"Shader container line {i + 1}: unknown language '{other}'.")
                    };

                    if (!seen.Add((currentStage, currentLanguage)))
                        throw new InvalidDataException($"Shader container line {i + 1}: duplicate stage {currentStage}/{currentLanguage}.");

                    stageOpen = true;
                    break;

                default:
                    throw new InvalidDataException($"Shader container line {i + 1}: unknown directive '{tokens[0]}'.");
            }
        }

        FlushCurrent();

        if (stages.Count == 0)
            throw new InvalidDataException("Shader container contains no @stage blocks.");

        string resolvedName = name.Length != 0 ? name : fallbackName!;
        return new ShaderContainer(resolvedName, version, stages);
    }
}
