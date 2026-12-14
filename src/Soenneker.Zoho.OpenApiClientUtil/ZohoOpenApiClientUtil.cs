using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Soenneker.Dictionaries.SingletonKeys;
using Soenneker.Extensions.Configuration;
using Soenneker.Extensions.ValueTask;
using Soenneker.Zoho.HttpClients.Abstract;
using Soenneker.Zoho.OpenApiClientUtil.Abstract;
using Soenneker.Zoho.OpenApiClient;

namespace Soenneker.Zoho.OpenApiClientUtil;

/// <inheritdoc cref="IZohoOpenApiClientUtil" />
public sealed class ZohoOpenApiClientUtil : IZohoOpenApiClientUtil
{
    private volatile Tuple<string, string>? _lastBaseUrl;
    private readonly SingletonKeyDictionary<(string ApiKey, string BaseUrl), ZohoOpenApiClient> _clients;
    private readonly IZohoOpenApiHttpClient _httpClientUtil;
    private readonly IConfiguration _configuration;
    private readonly string _baseUrl;

    public ZohoOpenApiClientUtil(IZohoOpenApiHttpClient httpClientUtil, IConfiguration configuration)
    {
        _httpClientUtil = httpClientUtil;
        _configuration = configuration;
        _baseUrl = configuration["Zoho:ClientBaseUrl"] ?? "https://www.zohoapis.com/crm/v8/";
        _clients = new SingletonKeyDictionary<(string ApiKey, string BaseUrl), ZohoOpenApiClient>(CreateClient);
    }

    private async ValueTask<ZohoOpenApiClient> CreateClient((string ApiKey, string BaseUrl) connectionKey, CancellationToken token)
    {
        (string accessToken, string baseUrl) = connectionKey;
        HttpClient httpClient = await _httpClientUtil.Get(accessToken, baseUrl, token).NoSync();

        var requestAdapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: httpClient)
        {
            BaseUrl = baseUrl
        };

        return new ZohoOpenApiClient(requestAdapter);
    }

    public ValueTask<ZohoOpenApiClient> Get(CancellationToken cancellationToken = default)
    {
        string accessToken = _configuration["Zoho:AccessToken"] ?? _configuration.GetStringStrict("Zoho:ApiKey");
        return Get(accessToken, _baseUrl, cancellationToken);
    }

    public ValueTask<ZohoOpenApiClient> Get(string apiKey, CancellationToken cancellationToken = default)
    {
        return Get(apiKey, _baseUrl, cancellationToken);
    }

    public ValueTask<ZohoOpenApiClient> Get(string apiKey, string baseUrl, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);

        if (apiKey.Contains('\0'))
            throw new ArgumentException("A credential cannot contain a null character.", nameof(apiKey));

        // Cache only URI normalization. Different credentials for the same endpoint share this work.
        Tuple<string, string>? url = _lastBaseUrl;
        if (url == null || url.Item1 != baseUrl)
        {
            string normalized = new Uri(baseUrl, UriKind.Absolute).AbsoluteUri.TrimEnd('/');
            _lastBaseUrl = url = Tuple.Create(baseUrl, normalized);
        }

        return _clients.Get((apiKey, url.Item2), cancellationToken);
    }

    public void Dispose()
    {
        _lastBaseUrl = null;
        _clients.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        _lastBaseUrl = null;
        return _clients.DisposeAsync();
    }
}
