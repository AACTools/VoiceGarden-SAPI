// Lending the Hugging Face token to the speech runtime: the runtime reads
// it from the process environment, so the loan must be exact and temporary.
// These tests touch one process-wide environment variable, so they live in
// a single class (xunit runs a class's tests one after another).

using VoiceGarden.UI.Services;
using Xunit;

namespace VoiceGarden.UI.Tests;

public sealed class HuggingFaceTokenTests
{
    private const string Variable = HuggingFaceToken.EnvironmentVariable;

    [Fact]
    public void LoanMakesTheTokenVisibleThenRestoresNothing()
    {
        Environment.SetEnvironmentVariable(Variable, null);
        try
        {
            using (HuggingFaceToken.LendToRuntime("hf_loan"))
                Assert.Equal("hf_loan", Environment.GetEnvironmentVariable(Variable));

            Assert.Null(Environment.GetEnvironmentVariable(Variable));
        }
        finally { Environment.SetEnvironmentVariable(Variable, null); }
    }

    [Fact]
    public void LoanRestoresWhatWasThereBefore()
    {
        Environment.SetEnvironmentVariable(Variable, "hf_before");
        try
        {
            using (HuggingFaceToken.LendToRuntime("hf_loan"))
                Assert.Equal("hf_loan", Environment.GetEnvironmentVariable(Variable));

            Assert.Equal("hf_before", Environment.GetEnvironmentVariable(Variable));
        }
        finally { Environment.SetEnvironmentVariable(Variable, null); }
    }

    [Fact]
    public void LoanTrimsTheToken()
    {
        Environment.SetEnvironmentVariable(Variable, null);
        try
        {
            using (HuggingFaceToken.LendToRuntime("  hf_pasted \r\n"))
                Assert.Equal("hf_pasted", Environment.GetEnvironmentVariable(Variable));
        }
        finally { Environment.SetEnvironmentVariable(Variable, null); }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NothingIsLentWithoutAToken(string? token)
    {
        Assert.Throws<ArgumentException>(() => HuggingFaceToken.LendToRuntime(token!));
    }
}
