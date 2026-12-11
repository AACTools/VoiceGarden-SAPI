using System.Globalization;
using System.Speech.Recognition;

namespace VoiceGarden.UI.Services;

/// <summary>
/// On-device transcription of a reference recording for voice cloning —
/// the transcript is what lets Qwen3 in-context cloning (and ZipVoice)
/// preserve accent and prosody. Mirrors VoiceGarden-AVSynth's
/// ReferenceTranscriber: best effort, falls back to typing it by hand.
/// </summary>
public static class ReferenceTranscriber
{
    /// <summary>
    /// Transcribe a WAV file with the installed Windows recognizer for
    /// <paramref name="bcp47"/>. Returns null when no recognizer is
    /// installed for that language or the audio could not be read — the
    /// caller then asks for the transcript manually.
    /// </summary>
    public static string? Transcribe(string wavPath, string bcp47) => Transcribe(wavPath, bcp47, out _);

    public static string? Transcribe(string wavPath, string bcp47, out string? detail)
    {
        detail = null;
        if (!File.Exists(wavPath)) return null;
        try
        {
            var culture = CultureInfo.GetCultureInfo(string.IsNullOrWhiteSpace(bcp47) ? "en-US" : bcp47);
            using var recognizer = new SpeechRecognitionEngine(culture);
            recognizer.LoadGrammar(new DictationGrammar());
            recognizer.SetInputToWaveFile(wavPath);

            // Recognize() yields one phrase per call until the audio runs out.
            var phrases = new List<string>();
            for (var i = 0; i < 64; i++)
            {
                RecognitionResult? result;
                try
                {
                    result = recognizer.Recognize();
                }
                catch (InvalidOperationException) when (phrases.Count > 0 && recognizer.AudioState == AudioState.Stopped)
                {
                    // SAPI can detach the WAV after delivering its final phrase.
                    break;
                }
                if (result == null) break;
                if (!string.IsNullOrWhiteSpace(result.Text)) phrases.Add(result.Text.Trim());
            }
            return phrases.Count == 0 ? null : string.Join(" ", phrases);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException
                                   or System.Runtime.InteropServices.COMException)
        {
            detail = ex.Message;
            return null;
        }
    }
}
