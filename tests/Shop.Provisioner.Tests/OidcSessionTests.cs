namespace Shop.Provisioner.Tests;

public sealed class OidcSessionTests
{
    private const string Redirect = "http://localhost:7401/auth/callback";

    [Fact]
    public void Challenge_matches_the_RFC_7636_example() =>
        OidcSession.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk").ShouldBe("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM");

    [Theory]
    [InlineData("""<input name="__RequestVerificationToken" type="hidden" value="a&#x2B;b" />""")]
    [InlineData("""<input value="a&#x2B;b" type="hidden" name="__RequestVerificationToken">""")]
    public void Antiforgery_token_is_read_and_decoded(string input) =>
        OidcSession.AntiforgeryToken($"""<form><input name="Email" value="x"/>{input}</form>""").ShouldBe("a+b");

    [Fact]
    public void Code_is_read_from_the_redirect() =>
        OidcSession.CodeFrom(new Uri($"{Redirect}?code=a%2Fb&state=s&iss=http%3A%2F%2Flocalhost"), Redirect, "s").ShouldBe("a/b");

    [Theory]
    [InlineData($"{Redirect}?code=c&state=other")]
    [InlineData($"{Redirect}?error=access_denied&state=s")]
    [InlineData("http://localhost:7999/auth/callback?code=c&state=s")]
    [InlineData("/Account/Login?returnUrl=x")]
    public void Any_other_redirect_is_refused(string location) =>
        Should.Throw<ProvisioningException>(() => OidcSession.CodeFrom(new Uri(location, UriKind.RelativeOrAbsolute), Redirect, "s"));
}
