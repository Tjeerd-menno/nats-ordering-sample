using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shop.Contracts;

namespace Shop.ServiceDefaults;

/// <summary>
/// Protects an API with OpenIdentityStack. Access tokens are opaque to the API: every request asks the
/// issuer's introspection endpoint, so revoked sessions, disabled users and withdrawn roles take effect on
/// the next call. Permissions come from that response only, never from roles.
/// </summary>
public static class AuthenticationExtensions
{
    public const string Scheme = "OpenIdentityStack";

    /// <summary>Reads Identity:Issuer and Identity:SecretsFile.</summary>
    public static TBuilder AddShopAuthentication<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        var issuer = new Uri(builder.Configuration["Identity:Issuer"] ?? "http://localhost:7400/");
        builder.Services.AddHttpClient<IntrospectionClient>(client =>
        {
            client.BaseAddress = issuer;
            client.Timeout = TimeSpan.FromSeconds(5);
        });
        builder.Services.AddAuthentication(Scheme).AddScheme<AuthenticationSchemeOptions, IntrospectionHandler>(Scheme, null);
        builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder(Scheme).RequireAuthenticatedUser().Build());
        return builder;
    }

    /// <summary>Requires one exact permission key from <see cref="Access.Permissions"/>.</summary>
    public static TEndpoint RequirePermission<TEndpoint>(this TEndpoint endpoint, string permission) where TEndpoint : IEndpointConventionBuilder =>
        endpoint.RequireAuthorization(policy => policy.RequireClaim(ShopClaims.Permission, permission));

    public static bool HasPermission(this ClaimsPrincipal user, string permission) => user.HasClaim(ShopClaims.Permission, permission);

    /// <summary>User id for people, client id for machine callers.</summary>
    public static string SubjectId(this ClaimsPrincipal user) =>
        user.FindFirstValue(ShopClaims.Subject) ?? throw new InvalidOperationException("The caller has no subject.");
}

public static class ShopClaims
{
    public const string Subject = "sub";
    public const string Permission = "permission";
}

public sealed class IntrospectionClient(HttpClient http, IConfiguration configuration)
{
    public async Task<IntrospectionResult?> IntrospectAsync(string token, CancellationToken cancellationToken)
    {
        // Read per call so a rotated secret is picked up without a restart.
        string secret = IdentitySecrets.Load(configuration["Identity:SecretsFile"]
            ?? throw new InvalidOperationException("Identity:SecretsFile is not configured.")).ShopApi;
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = Access.Audience,
            ["client_secret"] = secret,
            ["token"] = token,
            ["token_type_hint"] = "access_token",
        });
        using HttpResponseMessage response = await http.PostAsync("connect/introspect", form, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<IntrospectionResult>(cancellationToken);
    }
}

public sealed record IntrospectionResult(
    [property: JsonPropertyName("active")] bool Active,
    [property: JsonPropertyName("sub")] string? Subject,
    [property: JsonPropertyName("aud")] JsonElement Audience,
    [property: JsonPropertyName("permissions")] string[]? Permissions)
{
    /// <summary>Exactly this API: a token that also targets another resource is ambiguous and refused.</summary>
    public bool Targets(string audience) => Audience.ValueKind switch
    {
        JsonValueKind.String => Audience.ValueEquals(audience),
        JsonValueKind.Array => Audience.GetArrayLength() == 1 && Audience[0].ValueEquals(audience),
        _ => false,
    };
}

internal sealed class IntrospectionHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
    UrlEncoder encoder, IntrospectionClient introspection) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out AuthenticationHeaderValue? header)
            || !string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(header.Parameter))
        {
            return AuthenticateResult.NoResult();
        }

        IntrospectionResult? result;
        try
        {
            result = await introspection.IntrospectAsync(header.Parameter, Context.RequestAborted);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException
            && !Context.RequestAborted.IsCancellationRequested)
        {
            Logger.LogError(exception, "Token introspection failed; refusing the request.");
            return AuthenticateResult.Fail("The identity provider could not validate the token.");
        }

        if (result is not { Active: true, Subject.Length: > 0 } || !result.Targets(Access.Audience))
        {
            return AuthenticateResult.Fail("The token is not valid for this API.");
        }

        var identity = new ClaimsIdentity(Scheme.Name, ShopClaims.Subject, ClaimTypes.Role);
        identity.AddClaim(new Claim(ShopClaims.Subject, result.Subject));
        identity.AddClaims((result.Permissions ?? []).Select(permission => new Claim(ShopClaims.Permission, permission)));
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return base.HandleChallengeAsync(properties);
    }
}
