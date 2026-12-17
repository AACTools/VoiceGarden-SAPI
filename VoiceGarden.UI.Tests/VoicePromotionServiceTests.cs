// The Uninstall path's elevation detection. Unpromote used to report success
// in a process that cannot write HKLM at all (see the comment in Unpromote).

using VoiceGarden.UI.Services;
using Xunit;

namespace VoiceGarden.UI.Tests;

public sealed class VoicePromotionServiceTests
{
    [Fact]
    public void UnpromoteClaimsOnlyWhatThisProcessCanDo()
    {
        // A token that was never promoted: nothing to delete. What matters
        // is the answer — "removed" only from a process that can write the
        // token roots. Before the fix a process that could not returned true
        // as well, and the caller told the user the voice was removed.
        var canWrite = VoicePromotionService.IsRunningAsAdmin();
        var removed = VoicePromotionService.Unpromote("VgTest-NeverPromoted-" + Guid.NewGuid().ToString("N"));

        Assert.Equal(canWrite, removed);
    }
}
