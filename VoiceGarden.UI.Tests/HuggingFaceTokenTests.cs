// Lending the Hugging Face token to the speech runtime: the runtime reads
// it from the process environment, so the loan must be exact, temporary and
// single. And the one call the app makes to Hugging Face itself, against a
// stand-in for it. These tests touch one process-wide environment variable,
// so they live in a single class (xunit runs a class's tests one after
// another).

using System.Net;
using System.Text;
using VoiceGarden.UI.Services;
using Xunit;

namespace VoiceGarden.UI.Tests;

public sealed class HuggingFaceTokenTests
{
    private const string Variable = HuggingFaceToken.EnvironmentVariable;

    /// <summary>A stand-in for huggingface.co: one fixed answer, remembering the request.</summary>
    private sealed class FixedHuggingFace(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private static HttpClient ClientFor(FixedHuggingFace huggingFace) => new(huggingFace);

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

    [Fact]
    public void ASecondLoanIsRefusedWhileTheFirstIsOut()
    {
        // The variable is the process's: a second loan would hand one
        // download the other's token.
        Environment.SetEnvironmentVariable(Variable, null);
        var first = HuggingFaceToken.LendToRuntime("hf_first");
        try
        {
            Assert.Throws<InvalidOperationException>(() => HuggingFaceToken.LendToRuntime("hf_second"));
            Assert.Equal("hf_first", Environment.GetEnvironmentVariable(Variable)); // not replaced
        }
        finally
        {
            first.Dispose();
            Environment.SetEnvironmentVariable(Variable, null);
        }
    }

    [Fact]
    public void AfterALoanIsReturnedAnotherCanBeTaken()
    {
        Environment.SetEnvironmentVariable(Variable, null);
        try
        {
            using (HuggingFaceToken.LendToRuntime("hf_first")) { }
            using (HuggingFaceToken.LendToRuntime("hf_second"))
                Assert.Equal("hf_second", Environment.GetEnvironmentVariable(Variable));
        }
        finally { Environment.SetEnvironmentVariable(Variable, null); }
    }

    [Fact]
    public void DisposingALoanTwiceIsHarmless()
    {
        Environment.SetEnvironmentVariable(Variable, "hf_before");
        try
        {
            var loan = HuggingFaceToken.LendToRuntime("hf_loan");
            loan.Dispose();
            loan.Dispose();
            Assert.Equal("hf_before", Environment.GetEnvironmentVariable(Variable));
        }
        finally { Environment.SetEnvironmentVariable(Variable, null); }
    }

    [Fact]
    public async Task WhoIsAsksHuggingFaceWithTheTokenAndReturnsTheAccount()
    {
        var huggingFace = new FixedHuggingFace(HttpStatusCode.OK, @"{""name"":""someone"",""type"":""user""}");

        var (account, problem) = await HuggingFaceToken.WhoIsAsync("  hf_token  ", ClientFor(huggingFace));

        Assert.Equal("someone", account);
        Assert.Null(problem);
        Assert.Equal("Bearer", huggingFace.LastRequest?.Headers.Authorization?.Scheme);
        Assert.Equal("hf_token", huggingFace.LastRequest?.Headers.Authorization?.Parameter); // trimmed
    }

    [Fact]
    public async Task WhoIsReportsATokenHuggingFaceRejects()
    {
        var (account, problem) = await HuggingFaceToken.WhoIsAsync("hf_bad", ClientFor(new(HttpStatusCode.Unauthorized, "")));

        Assert.Null(account);
        Assert.Equal("rejected", problem);
    }

    [Fact]
    public async Task WhoIsReportsAnAnswerItCannotReadInsteadOfThrowing()
    {
        var (account, problem) = await HuggingFaceToken.WhoIsAsync("hf_x", ClientFor(new(HttpStatusCode.OK, "<html>not json</html>")));

        Assert.Null(account);
        Assert.NotNull(problem);
        Assert.NotEqual("rejected", problem);
    }

    [Fact]
    public async Task WhoIsReportsAFailureOnHuggingFacesSide()
    {
        var (_, problem) = await HuggingFaceToken.WhoIsAsync("hf_x", ClientFor(new(HttpStatusCode.InternalServerError, "")));

        Assert.Equal("HTTP 500", problem);
    }

    [Fact]
    public async Task WhoIsConfirmsNothingWhenTheAnswerNamesNoAccount()
    {
        // A 200 without "name" would otherwise read as "✓ Hugging Face user ".
        var (account, problem) = await HuggingFaceToken.WhoIsAsync("hf_x", ClientFor(new(HttpStatusCode.OK, @"{""id"":""abc""}")));

        Assert.Null(account);
        Assert.False(string.IsNullOrEmpty(problem));
    }
}
