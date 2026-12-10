using Microsoft.Win32;

namespace VoiceGarden.UI.Services;

/// <summary>
/// What an installed offline voice records about its model, in the voice's
/// <c>VoiceGardenConfig</c> registry key. The SAPI adapter reads these back
/// when it speaks: the model's files, its type and, since 0.7.1, its sample
/// rate.
/// </summary>
/// <remarks>
/// Pure (no registry access), so both token writers share it, the direct one
/// and the <c>.reg</c> file, and the tests can link it.
/// </remarks>
public static class SherpaTokenValues
{
    /// <summary>
    /// The model's sample rate in Hz. The adapter chooses its audio format
    /// from it. Without the value it assumes 24 kHz, so a voice of a 22.05 kHz
    /// model played 9% too fast and one of a 16 kHz model 50% too fast.
    /// </summary>
    public const string SampleRateName = "SampleRate";

    /// <summary>A model as its voice's token describes it. A path is null when the model has no such file.</summary>
    public sealed record Model(
        int Type,
        string ModelPath,
        string? TokensPath,
        string? DataDir,
        string? VoicesPath,
        string? LexiconPath,
        int? SampleRate);

    /// <summary>The VoiceGardenConfig values for a model, in write order.</summary>
    public static List<(string Name, object Value, RegistryValueKind Kind)> Config(Model model)
    {
        var values = new List<(string, object, RegistryValueKind)>
        {
            ("EngineType", "Sherpa", RegistryValueKind.String),
            ("SherpaOnnxModelType", model.Type, RegistryValueKind.DWord),
            ("SherpaOnnxModelPath", model.ModelPath, RegistryValueKind.String),
        };
        AddFile(values, "SherpaOnnxTokens", model.TokensPath);
        AddFile(values, "SherpaOnnxDataDir", model.DataDir);
        AddFile(values, "SherpaOnnxVoices", model.VoicesPath);
        AddFile(values, "SherpaOnnxLexicon", model.LexiconPath);
        if (model.SampleRate is > 0)
            values.Add((SampleRateName, model.SampleRate.Value, RegistryValueKind.DWord));
        return values;
    }

    /// <summary>The same values, as lines of a .reg file.</summary>
    public static List<string> RegLines(Model model) => Config(model).Select(RegLine).ToList();

    private static void AddFile(List<(string Name, object Value, RegistryValueKind Kind)> values, string name, string? path)
    {
        if (path != null) values.Add((name, path, RegistryValueKind.String));
    }

    private static string RegLine((string Name, object Value, RegistryValueKind Kind) value) => value.Kind switch
    {
        RegistryValueKind.DWord => "\"" + value.Name + "\"=dword:" + Convert.ToUInt32(value.Value).ToString("X8"),
        // .reg files escape a backslash by doubling it.
        _ => "\"" + value.Name + "\"=\"" + ((string)value.Value).Replace("\\", "\\\\") + "\"",
    };
}
