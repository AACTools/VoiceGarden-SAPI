// What the Voices tab says after loading: information stays on the status
// line; only problems reach the banner, which is announced assertively.

using VoiceGarden.UI.Models;
using Xunit;

namespace VoiceGarden.UI.Tests;

public sealed class LoadNotesTests
{
    [Fact]
    public void InformationStaysOffTheBanner()
    {
        var notes = new LoadNotes();
        notes.Info("15 more Phonon TTS voices need a Hugging Face token (Credentials tab). Licence of those voices: CC-BY-NC-4.0 (not for commercial use).");

        Assert.Empty(notes.Banner());
        Assert.Single(notes.StatusLine());
    }

    [Fact]
    public void AColonInAnInformationalNoteDoesNotMakeItAnError()
    {
        // The banner used to be built from every note containing a colon, so
        // this sentence — shown to every user without a token — was a red,
        // assertively announced banner on each load.
        var notes = new LoadNotes();
        notes.Info("Licence of those voices: CC-BY-NC-4.0 (not for commercial use).");

        Assert.Empty(notes.Banner());
    }

    [Fact]
    public void ProblemsReachBothTheStatusLineAndTheBanner()
    {
        var notes = new LoadNotes();
        notes.Problem("Phonon TTS: its voices could not be read from the speech runtime - boom");
        notes.Info("And by the way");

        Assert.Equal(new[] { "Phonon TTS: its voices could not be read from the speech runtime - boom" }, notes.Banner());
        Assert.Equal(2, notes.StatusLine().Count()); // in order, everything
        Assert.Equal(2, notes.Count);
    }

    [Fact]
    public void AProblemWithoutAColonIsStillAProblem()
    {
        // The other side of the old rule: an error with no colon was missed.
        var notes = new LoadNotes();
        notes.Problem("Hugging Face did not answer");

        Assert.Single(notes.Banner());
    }
}
