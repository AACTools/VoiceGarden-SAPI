using Microsoft.Win32;
using VoiceGarden.UI.Services;
using Xunit;

namespace VoiceGarden.UI.Tests;

/// <summary>
/// What an installed offline voice records. The SAPI adapter picks its audio
/// format from the voice's SampleRate, so a voice of a 16 kHz or 22.05 kHz
/// model played too fast while no rate was recorded (before 0.7.1).
/// </summary>
public class SherpaTokenValuesTests
{
    private static SherpaTokenValues.Model Piper(int? sampleRate) => new(
        Type: 0,
        ModelPath: @"C:\models\piper-en_US-amy-low\en_US-amy-low.onnx",
        TokensPath: @"C:\models\piper-en_US-amy-low\tokens.txt",
        DataDir: null,
        VoicesPath: null,
        LexiconPath: null,
        SampleRate: sampleRate);

    [Fact]
    public void SampleRateIsRecordedAsADwordWhenTheCatalogStatesOne()
    {
        foreach (var rate in new[] { 16000, 22050, 24000 })
        {
            var value = Assert.Single(SherpaTokenValues.Config(Piper(rate)), v => v.Name == SherpaTokenValues.SampleRateName);
            Assert.Equal(RegistryValueKind.DWord, value.Kind);
            Assert.Equal(rate, value.Value);
        }
    }

    [Fact]
    public void NoSampleRateIsRecordedWhenTheCatalogStatesNone()
    {
        foreach (var none in new int?[] { null, 0, -1 })
        {
            var names = SherpaTokenValues.Config(Piper(none)).Select(v => v.Name);
            Assert.DoesNotContain(SherpaTokenValues.SampleRateName, names);
        }
    }

    [Fact]
    public void FilesTheModelDoesNotHaveAreLeftOut()
    {
        var names = SherpaTokenValues.Config(Piper(16000)).Select(v => v.Name);
        Assert.Equal(
            new[] { "EngineType", "SherpaOnnxModelType", "SherpaOnnxModelPath", "SherpaOnnxTokens", "SampleRate" },
            names);
    }

    [Fact]
    public void RegLinesRecordWhatTheDirectWriterRecords()
    {
        // The .reg file (bulk install) and the direct writer must agree.
        var model = Piper(22050);
        var values = SherpaTokenValues.Config(model);
        var lines = SherpaTokenValues.RegLines(model);

        Assert.Equal(values.Select(v => v.Name), lines.Select(NameOf));
        Assert.Contains("\"EngineType\"=\"Sherpa\"", lines);
        Assert.Contains("\"SherpaOnnxModelType\"=dword:00000000", lines);
        Assert.Contains("\"SampleRate\"=dword:00005622", lines); // 22050
        // a .reg file escapes a backslash by doubling it
        Assert.Contains("\"SherpaOnnxModelPath\"=\"C:\\\\models\\\\piper-en_US-amy-low\\\\en_US-amy-low.onnx\"", lines);
    }

    // (0 is "unknown" and records nothing: NoSampleRateIsRecordedWhenTheCatalogStatesNone.)
    [Theory]
    [InlineData(1, "00000001")]
    [InlineData(8000, "00001F40")]
    [InlineData(16000, "00003E80")]
    [InlineData(22050, "00005622")]
    [InlineData(24000, "00005DC0")]
    [InlineData(44100, "0000AC44")]
    [InlineData(48000, "0000BB80")]
    public void ARateIsEightHexDigitsInARegFile(int rate, string hex)
    {
        var line = Assert.Single(SherpaTokenValues.RegLines(Piper(rate)), l => l.StartsWith("\"SampleRate\"="));
        Assert.Equal($"\"SampleRate\"=dword:{hex}", line);
    }

    private static string NameOf(string line) => line.Split('"')[1];
}
