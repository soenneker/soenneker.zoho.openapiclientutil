using System;
using System.Collections.Concurrent;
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
    private static readonly AnonymousAuthenticationProvider _authenticationProvider = new();
    private const string _defaultBaseUrl = "https://www.zohoapis.com/crm/v8/";
    private static readonly Tuple<string, string> _defaultEndpoint = Tuple.Create(_defaultBaseUrl, _defaultBaseUrl.TrimEnd('/'));
    private volatile Tuple<string, string>? _primaryEndpoint = _defaultEndpoint;
    private ConcurrentDictionary<string, string>? _otherEndpoints;
    private readonly SingletonKeyDictionary<(string ApiKey, string BaseUrl), ZohoOpenApiClient> _clients;
    private readonly IConfiguration _configuration;
    private readonly string _baseUrl;

    public ZohoOpenApiClientUtil(IZohoOpenApiHttpClient httpClientUtil, IConfiguration configuration)
    {
        _configuration = configuration;
        _baseUrl = configuration["Zoho:ClientBaseUrl"] ?? _defaultBaseUrl;
        _clients = new SingletonKeyDictionary<(string ApiKey, string BaseUrl), ZohoOpenApiClient>();
        _clients.SetInitialization(httpClientUtil, CreateClient);
    }

    private static async ValueTask<ZohoOpenApiClient> CreateClient(IZohoOpenApiHttpClient httpClientUtil,
        (string ApiKey, string BaseUrl) connectionKey, CancellationToken token)
    {
        (string accessToken, string baseUrl) = connectionKey;
        HttpClient httpClient = await httpClientUtil.Get(accessToken, baseUrl, token).NoSync();

        var requestAdapter = new HttpClientRequestAdapter(_authenticationProvider, httpClient: httpClient)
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
        Tuple<string, string>? endpoint = _primaryEndpoint;
        string normalized = endpoint?.Item1 == baseUrl ? endpoint.Item2 : NormalizeEndpoint(baseUrl, endpoint);
        return _clients.Get((apiKey, normalized), cancellationToken);
    }

    private static string Canonicalize(string baseUrl) => new Uri(baseUrl, UriKind.Absolute).AbsoluteUri.TrimEnd('/');

    private string NormalizeEndpoint(string baseUrl, Tuple<string, string>? previous)
    {
        if (baseUrl == _defaultBaseUrl)
            return _defaultEndpoint.Item2;

        // Keep single-endpoint providers free of extra cache storage.
        if (previous is null || ReferenceEquals(previous, _defaultEndpoint))
        {
            string normalized = Canonicalize(baseUrl);
            _primaryEndpoint = Tuple.Create(baseUrl, normalized);
            return normalized;
        }

        ConcurrentDictionary<string, string> cache = LazyInitializer.EnsureInitialized(ref _otherEndpoints,
            static () => new ConcurrentDictionary<string, string>(2, 7, StringComparer.Ordinal));
        if (cache.TryGetValue(baseUrl, out string? value))
            return value;

        value = Canonicalize(baseUrl);
        // Bound alternate spellings without taking a lock on cache hits.
        lock (cache)
        {
            if (cache.Count < 64)
                cache.TryAdd(baseUrl, value);
            else
                _primaryEndpoint = Tuple.Create(baseUrl, value);
        }

        return value;
    }

    public void Dispose()
    {
        _primaryEndpoint = null;
        _otherEndpoints = null;
        _clients.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        _primaryEndpoint = null;
        _otherEndpoints = null;
        return _clients.DisposeAsync();
    }
}
