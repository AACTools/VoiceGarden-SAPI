// The Uninstall path's elevation detection. Unpromote used to report success
// in a process that cannot write HKLM at all (see the comment in Unpromote).

using Microsoft.Win32;
using VoiceGarden.UI.Services;
using Xunit;

namespace VoiceGarden.UI.Tests;

public sealed class VoicePromotionServiceTests
{
    /// <summary>
    /// Whether this process can open the token roots for writing — the
    /// condition Unpromote's answer should depend on, and nothing else (not
    /// "is this an administrator", which is not the same thing on every
    /// machine).
    /// </summary>
    private static bool CanWriteTokenRoots()
    {
        try
        {
            using var sapi = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Speech\Voices\Tokens", writable: true);
            using var oneCore = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens", writable: true);
            return true;
        }
        catch (System.Security.SecurityException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    [Fact]
    public void UnpromoteClaimsARemovalOnlyFromAProcessThatCanWriteTheTokenRoots()
    {
        // A token that was never promoted: nothing to delete, so the answer
        // says only whether this process may. Before the fix a process that
        // could not write returned true as well, and the caller told the
        // user the voice was removed.
        var removed = VoicePromotionService.Unpromote("VgTest-NeverPromoted-" + Guid.NewGuid().ToString("N"));

        Assert.Equal(CanWriteTokenRoots(), removed);
    }
}
