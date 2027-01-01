using System.Net.Http.Json;
using System.Text.Json;

namespace Shop.Provisioner;

public sealed class ProvisioningException(string message) : Exception(message);

public static class Http
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(3);

    /// <summary>Own cookie jar; redirects stay visible because the authorization code is read from one.</summary>
    public static HttpMessageHandler NewHandler() => new SocketsHttpHandler { AllowAutoRedirect = false };

    public static async Task WaitUntilHealthyAsync(HttpClient http, string path)
    {
        long started = TimeProvider.System.GetTimestamp();
        while (true)
        {
            string problem;
            try
            {
                using HttpResponseMessage response = await http.GetAsync(path);
                if (response.IsSuccessStatusCode)
                {
                    return;
                }
                problem = $"HTTP {(int)response.StatusCode}";
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
            {
                problem = exception.Message;
            }
            if (TimeProvider.System.GetElapsedTime(started) > StartupTimeout)
            {
                throw new ProvisioningException($"{http.BaseAddress}{path} did not become healthy: {problem}");
            }
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
    }
}

/// <summary>JSON over HTTP that turns a refusal into a message naming the call and the server's reason, never the request body.</summary>
public sealed class JsonApi(HttpClient http)
{
    private sealed record Page<T>(T[] Items, int TotalCount);

    public Task<T> GetAsync<T>(string path) => SendAsync<T>(HttpMethod.Get, path);

    public async Task<List<T>> ListAsync<T>(string path)
    {
        var items = new List<T>();
        for (int number = 1; ; number++)
        {
            Page<T> page = await GetAsync<Page<T>>($"{path}{(path.Contains('?') ? '&' : '?')}page={number}&pageSize=50");
            items.AddRange(page.Items);
            if (page.Items.Length == 0 || items.Count >= page.TotalCount)
            {
                return items;
            }
        }
    }

    public async Task<T> SendAsync<T>(HttpMethod method, string path, object? body = null)
    {
        using HttpResponseMessage response = await SendCoreAsync(method, path, body);
        return await response.Content.ReadFromJsonAsync<T>()
            ?? throw new ProvisioningException($"{method} {path} returned no content.");
    }

    public async Task SendAsync(HttpMethod method, string path, object? body = null) =>
        (await SendCoreAsync(method, path, body)).Dispose();

    private async Task<HttpResponseMessage> SendCoreAsync(HttpMethod method, string path, object? body)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        HttpResponseMessage response = await http.SendAsync(request);
        if (response.IsSuccessStatusCode)
        {
            return response;
        }
        using (response)
        {
            throw new ProvisioningException(
                $"{method} {path} returned {(int)response.StatusCode}. {Reason(await response.Content.ReadAsStringAsync())}".TrimEnd());
        }
    }

    private static string Reason(string body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind != JsonValueKind.Object ? "" : string.Join(" ", document.RootElement.EnumerateObject()
                .Where(property => property.Name is "code" or "error" or "title" or "detail" or "message" or "errors")
                .Select(property => property.Value.ToString()));
        }
        catch (JsonException)
        {
            return "";
        }
    }
}
