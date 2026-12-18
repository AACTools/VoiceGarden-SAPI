using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace VoiceGarden.UI.Services;

/// <summary>
/// The token for models the speech runtime's catalogue marks as gated.
/// The runtime takes it from the process environment (HF_TOKEN, or
/// HUGGING_FACE_HUB_TOKEN) and from nothing else — there is no credential
/// to pass it. So the app keeps the token as the engine's optional
/// credential and lends it to the runtime for the one call that needs it.
///
/// The variable is the process's, for as long as the loan is out, so any
/// child process the app starts meanwhile inherits it. The app starts
/// children only on the user's say-so (the elevated reg.exe of an install,
/// regsvr32 for the adapter, explorer for a folder, its own elevated
/// relaunch), none of which reads it; the loan does not outlive the
/// download that asked for it.
/// </summary>
public static class HuggingFaceToken
{
    /// <summary>The name the runtime documents. Its second name, HUGGING_FACE_HUB_TOKEN, is left as the user set it.</summary>
    public const string EnvironmentVariable = "HF_TOKEN";

    /// <summary>Both names the runtime reads, in its order of preference.</summary>
    public static readonly IReadOnlyList<string> EnvironmentVariables = new[] { EnvironmentVariable, "HUGGING_FACE_HUB_TOKEN" };

    private const string WhoAmIUrl = "https://huggingface.co/api/whoami-v2";

    private static int _loanOutstanding;

    /// <summary>
    /// Make <paramref name="token"/> the one the runtime sees, until the
    /// result is disposed; that restores what the variable held before.
    /// One loan at a time: the variable is the process's, so a second loan
    /// while the first is out would hand one download the other's token. It
    /// is refused — the callers download one model at a time, so it would be
    /// a bug in them, not a situation to quieten.
    /// </summary>
    public static IDisposable LendToRuntime(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("A token is required to lend one.", nameof(token));
        if (Interlocked.CompareExchange(ref _loanOutstanding, 1, 0) != 0)
            throw new InvalidOperationException("A token is already lent to the runtime; one download with a token at a time.");
        try
        {
            return new Loan(token.Trim());
        }
        catch
        {
            Interlocked.Exchange(ref _loanOutstanding, 0); // nothing was lent
            throw;
        }
    }

    private sealed class Loan : IDisposable
    {
        private readonly string? _previous = Environment.GetEnvironmentVariable(EnvironmentVariable);
        private int _returned;

        public Loan(string token) => Environment.SetEnvironmentVariable(EnvironmentVariable, token);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _returned, 1) != 0) return;
            Environment.SetEnvironmentVariable(EnvironmentVariable, _previous);
            Interlocked.Exchange(ref _loanOutstanding, 0);
        }
    }

    /// <summary>
    /// Ask Hugging Face whose token this is. This is the only call the app
    /// makes to Hugging Face itself: the runtime cannot check a gated token
    /// short of downloading, and it learns whether a model's terms were
    /// accepted only when that model is downloaded. So a confirmed account
    /// means the token is valid — not that every gated model is unlocked.
    /// </summary>
    /// <returns>The account name, or the problem: "rejected" when Hugging
    /// Face did not accept the token, "timeout", or the failure's text.
    /// Never throws: the caller shows the problem.</returns>
    public static async Task<(string? account, string? problem)> WhoIsAsync(
        string token, HttpClient? http = null, CancellationToken cancellationToken = default)
    {
        var ownClient = http == null;
        http ??= new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, WhoAmIUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return (null, "rejected");
            if (!response.IsSuccessStatusCode)
                return (null, $"HTTP {(int)response.StatusCode}");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var name = document.RootElement.TryGetProperty("name", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
            // An answer that names no account confirms nothing.
            return string.IsNullOrWhiteSpace(name)
                ? (null, "Hugging Face answered without naming an account")
                : (name, null);
        }
        catch (Exception ex)
        {
            // Whatever went wrong is the answer — "timeout" when Hugging
            // Face did not answer in time, else the failure's own words.
            var timedOut = ex is TaskCanceledException && !cancellationToken.IsCancellationRequested;
            return (null, timedOut ? "timeout" : ex.Message);
        }
        finally
        {
            if (ownClient) http.Dispose();
        }
    }
}
