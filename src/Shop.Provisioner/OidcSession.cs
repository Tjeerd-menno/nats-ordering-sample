using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Buffers.Text;

namespace Shop.Provisioner;

public sealed record Tokens(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("id_token")] string? IdToken);

/// <summary>
/// One person's browser session at the issuer: signs in through the real login form and runs the
/// authorization code flow with PKCE. Needs a client with its own cookies that does not follow redirects.
/// </summary>
public sealed partial class OidcSession(HttpClient http)
{
    /// <summary>False when the issuer shows the login form again, which means it refused the credentials.</summary>
    public async Task<bool> SignInAsync(string email, string password)
    {
        string page = await http.GetStringAsync("Account/Login");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = password,
            ["__RequestVerificationToken"] = AntiforgeryToken(page),
        });
        using HttpResponseMessage response = await http.PostAsync("Account/Login", form);
        return response.StatusCode switch
        {
            HttpStatusCode.Redirect => true,
            HttpStatusCode.OK => false,
            _ => throw new ProvisioningException($"The login form returned {(int)response.StatusCode}."),
        };
    }

    public async Task<Tokens> GetTokensAsync(string clientId, string redirectUri, string scope, string? clientSecret = null)
    {
        (string verifier, string challenge) = NewPkce();
        string state = RandomText();
        using HttpResponseMessage authorization = await http.GetAsync("connect/authorize?response_type=code"
            + $"&client_id={Uri.EscapeDataString(clientId)}&redirect_uri={Uri.EscapeDataString(redirectUri)}"
            + $"&scope={Uri.EscapeDataString(scope)}&state={state}&nonce={RandomText()}"
            + $"&code_challenge={challenge}&code_challenge_method=S256");

        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["code"] = CodeFrom(authorization.Headers.Location, redirectUri, state),
            ["code_verifier"] = verifier,
        };
        if (clientSecret is not null)
        {
            form["client_secret"] = clientSecret;
        }
        using var content = new FormUrlEncodedContent(form);
        using HttpResponseMessage response = await http.PostAsync("connect/token", content);
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<Tokens>())!
            : throw new ProvisioningException($"The token endpoint returned {(int)response.StatusCode} for {clientId}.");
    }

    public static (string Verifier, string Challenge) NewPkce()
    {
        string verifier = RandomText();
        return (verifier, Challenge(verifier));
    }

    public static string Challenge(string verifier) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    public static string AntiforgeryToken(string html) =>
        AntiforgeryInput().Match(html) is { Success: true } match
            ? WebUtility.HtmlDecode(match.Groups["value"].Value)
            : throw new ProvisioningException("The login page has no antiforgery token.");

    /// <summary>Reads the code from the redirect to the client without following it.</summary>
    public static string CodeFrom(Uri? location, string redirectUri, string state)
    {
        if (location is not { IsAbsoluteUri: true } || location.GetLeftPart(UriPartial.Path) != redirectUri)
        {
            throw new ProvisioningException($"The issuer did not redirect to {redirectUri}. Is it registered, and is the user allowed to sign in?");
        }
        Dictionary<string, string> query = location.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair.ElementAtOrDefault(1) ?? ""));
        if (query.TryGetValue("error", out string? error))
        {
            throw new ProvisioningException($"The issuer refused authorization: {error}.");
        }
        return query.GetValueOrDefault("state") == state && query.TryGetValue("code", out string? code)
            ? code
            : throw new ProvisioningException("The authorization response has no code or belongs to another request.");
    }

    private static string RandomText() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    [GeneratedRegex("""<input(?=[^>]*\bname="__RequestVerificationToken")[^>]*\bvalue="(?<value>[^"]+)""")]
    private static partial Regex AntiforgeryInput();
}
