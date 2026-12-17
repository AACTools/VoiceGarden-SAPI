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
/// </summary>
public static class HuggingFaceToken
{
    /// <summary>The name the runtime documents. Its second name, HUGGING_FACE_HUB_TOKEN, is left as the user set it.</summary>
    public const string EnvironmentVariable = "HF_TOKEN";

    private const string WhoAmIUrl = "https://huggingface.co/api/whoami-v2";

    /// <summary>
    /// Make <paramref name="token"/> the one the runtime sees, until the
    /// result is disposed; that restores what the variable held before.
    /// </summary>
    public static IDisposable LendToRuntime(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("A token is required to lend one.", nameof(token));
        return new Loan(token.Trim());
    }

    private sealed class Loan : IDisposable
    {
        private readonly string? _previous = Environment.GetEnvironmentVariable(EnvironmentVariable);

        public Loan(string token) => Environment.SetEnvironmentVariable(EnvironmentVariable, token);

        public void Dispose() => Environment.SetEnvironmentVariable(EnvironmentVariable, _previous);
    }

    /// <summary>
    /// Ask Hugging Face whose token this is. This is the only call the app
    /// makes to Hugging Face itself: the runtime cannot check a gated token
    /// short of downloading, and it learns whether a model's terms were
    /// accepted only when that model is downloaded. So a confirmed account
    /// means the token is valid — not that every gated model is unlocked.
    /// </summary>
    /// <returns>The account name, or the problem: "rejected" when Hugging
    /// Face did not accept the token, "timeout", or the failure's text.</returns>
    public static async Task<(string? account, string? problem)> WhoIsAsync(
        string token, HttpClient? http = null, CancellationToken cancellationToken = default)
    {
        http ??= new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var request = new HttpRequestMessage(HttpMethod.Get, WhoAmIUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return (null, "rejected");
            if (!response.IsSuccessStatusCode)
                return (null, $"HTTP {(int)response.StatusCode}");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var name = document.RootElement.TryGetProperty("name", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
            return (name ?? "", null);
        }
        catch (HttpRequestException ex)
        {
            return (null, ex.Message);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, "timeout");
        }
    }
}
