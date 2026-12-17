// The Uninstall path's elevation detection. Unpromote used to report success
// in a process that cannot write HKLM at all (see the comment in Unpromote).

using VoiceGarden.UI.Services;
using Xunit;

namespace VoiceGarden.UI.Tests;

public sealed class VoicePromotionServiceTests
{
    [Fact]
    public void UnpromoteDoesNotClaimSuccessWhenItCannotWriteHklm()
    {
        if (VoicePromotionService.IsRunningAsAdmin())
            return; // an elevated host really can write; nothing to assert here

        // Before the fix this returned true — and the caller told the user the
        // voice was removed, without ever starting the elevated import.
        Assert.False(VoicePromotionService.Unpromote("VgTest-NeverPromoted-" + Guid.NewGuid().ToString("N")));
    }
}
