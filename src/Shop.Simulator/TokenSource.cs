using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Shop.Contracts;

namespace Shop.Simulator;

/// <summary>Gets the simulator's own access token (client credentials) and reuses it until shortly before it expires.</summary>
public sealed class TokenSource(IHttpClientFactory clients, IConfiguration configuration, TimeProvider clock)
{
    public const string HttpClientName = "identity";
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(30);

    private string? _token;
    private DateTimeOffset _refreshAt;

    /// <summary>Not thread-safe: the simulator places one order at a time.</summary>
    public async Task<string> GetAsync(CancellationToken cancellationToken)
    {
        if (_token is not null && clock.GetUtcNow() < _refreshAt)
        {
            return _token;
        }

        IdentitySecrets secrets = IdentitySecrets.Load(configuration["Identity:SecretsFile"]
            ?? throw new InvalidOperationException("Identity:SecretsFile is not configured."));
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = Access.Clients.Simulator,
            ["client_secret"] = secrets.Simulator,
            ["scope"] = Access.Scope,
        });
        using HttpClient http = clients.CreateClient(HttpClientName);
        using HttpResponseMessage response = await http.PostAsync("connect/token", form, cancellationToken);
        response.EnsureSuccessStatusCode();
        TokenResponse token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken)
            ?? throw new InvalidOperationException("The token response is empty.");
        _refreshAt = clock.GetUtcNow() + TimeSpan.FromSeconds(token.ExpiresIn) - ExpiryMargin;
        return _token = token.AccessToken;
    }

    /// <summary>Call when the API refused the token.</summary>
    public void Forget() => _token = null;

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token"), JsonRequired] string AccessToken,
        [property: JsonPropertyName("expires_in"), JsonRequired] int ExpiresIn);
}
