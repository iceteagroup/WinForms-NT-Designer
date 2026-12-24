// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WinFormsNT.Designer.DataSources;

/// <summary>How a service wants to know who calls it.</summary>
public enum ServiceSignIn
{
    None,

    /// <summary>A token in the Authorization header.</summary>
    BearerToken,

    /// <summary>A key in a header the service names.</summary>
    ApiKey,
}

/// <summary>Where a service or its description is, and the sign-in it takes.</summary>
public sealed record ServiceAddress
{
    /// <summary>A URL, or a file with a description.</summary>
    public required string Location { get; init; }

    public ServiceSignIn SignIn { get; init; }

    /// <summary>The header an API key goes in.</summary>
    public string Header { get; init; } = "X-Api-Key";

    /// <summary>The token or key: kept in the user secrets, never in the project.</summary>
    public string Secret { get; init; } = "";

    public bool HasSecret => SignIn != ServiceSignIn.None && Secret.Length > 0;

    /// <summary>Never the secret.</summary>
    public override string ToString() => $"ServiceAddress {Location}";

    /// <summary>What is missing before it can be read, or null.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Location) ? "Enter the address of the service, or of its OpenAPI description."
            : Url is null && !File.Exists(Location) ? "Enter a URL that starts with https:// or http://, or the path of a file."
            : SignIn != ServiceSignIn.None && Secret.Length == 0 ? "Enter the token or key, or choose no sign-in."
            : SignIn != ServiceSignIn.None && Secret.Any(c => c is < ' ' or > '~') ? "The token or key has a character a header cannot have."
            : SignIn == ServiceSignIn.ApiKey && !Regex.IsMatch(Header, @"^[A-Za-z0-9!#$%&'*+.^_`|~-]+$") ? "Enter the name of the header the key goes in."
            : null;

    internal Uri? Url => WebUrl(Location);

    /// <summary>A text as an http or https address, or null.</summary>
    public static Uri? WebUrl(string text) => Uri.TryCreate(text.Trim(), UriKind.Absolute, out Uri? url) && url.Scheme is "http" or "https" ? url : null;
}

/// <summary>What was found at an address: an OpenAPI description, or an answer of the service itself.</summary>
internal sealed record ServiceDocument(string Text, bool IsDescription, Uri? Url);

internal static class ServiceReader
{
    private const int MaxLength = 32 * 1024 * 1024;

    /// <summary>Where services usually have their description, tried when an address is a web page or answers nothing.</summary>
    private static readonly string[] s_usual = ["openapi/v1.json", "swagger/v1/swagger.json", "openapi.json", "swagger.json", "v3/api-docs"];

    public static async Task<ServiceDocument> ReadAsync(ServiceAddress address, CancellationToken cancellationToken)
    {
        if (address.Url is not { } url)
        {
            string text = await File.ReadAllTextAsync(address.Location, cancellationToken).ConfigureAwait(false);
            return Classify(text, null) ?? throw new DataSourceException("The file is neither an OpenAPI description nor JSON.");
        }

        // A key in a header would follow a redirect to another server.
        using HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = address.SignIn != ServiceSignIn.ApiKey }) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MaxLength };
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*", 0.5));
        if (address.SignIn == ServiceSignIn.BearerToken)
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", address.Secret);
        }
        else if (address.SignIn == ServiceSignIn.ApiKey)
        {
            http.DefaultRequestHeaders.TryAddWithoutValidation(address.Header, address.Secret);
        }

        (string? found, string problem) = await GetAsync(http, url, cancellationToken).ConfigureAwait(false);
        if (found is not null && Classify(found, url) is { } document)
        {
            return document;
        }

        foreach (Uri candidate in s_usual.Select(u => new Uri(url, u)).Concat(s_usual.Select(u => new Uri(url, "/" + u))).Distinct())
        {
            (string? text, _) = await GetAsync(http, candidate, cancellationToken).ConfigureAwait(false);
            if (text is not null && Classify(text, candidate) is { IsDescription: true } description)
            {
                return description;
            }
        }

        throw new DataSourceException(found is null ? problem : "The address answers neither an OpenAPI description nor JSON.");
    }

    private static async Task<(string? Text, string Problem)> GetAsync(HttpClient http, Uri url, CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await http.GetAsync(url, cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? (await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false), "")
                : (null, $"The service answered {(int)response.StatusCode} ({response.ReasonPhrase})." + ((int)response.StatusCode is 401 or 403 ? " It may need a sign-in." : ""));
        }
        catch (HttpRequestException ex)
        {
            return (null, ex.GetBaseException().Message);
        }
        catch (InvalidOperationException)
        {
            return (null, "The answer's character set is not known.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, "The service did not answer in time.");
        }
    }

    private static ServiceDocument? Classify(string text, Uri? url)
    {
        // YAML: its first key that is not a comment.
        if (Regex.IsMatch(text, @"\A(?:\uFEFF)?(?:\s*#[^\n]*\n|---\s*\n|\s*\n)*[""']?(?:openapi|swagger)[""']?\s*:"))
        {
            return new ServiceDocument(text, true, url);
        }

        try
        {
            using JsonDocument json = JsonDocument.Parse(text.TrimStart('\uFEFF'), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return json.RootElement.ValueKind switch
            {
                JsonValueKind.Object => new ServiceDocument(text, json.RootElement.TryGetProperty("openapi", out _) || json.RootElement.TryGetProperty("swagger", out _), url),
                JsonValueKind.Array => new ServiceDocument(text, false, url),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
