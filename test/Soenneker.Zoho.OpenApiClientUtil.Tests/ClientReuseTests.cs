using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Soenneker.Zoho.OpenApiClientUtil.Abstract;
using Soenneker.Zoho.OpenApiClientUtil.Registrars;

namespace Soenneker.Zoho.OpenApiClientUtil.Tests;

public sealed class ClientReuseTests
{
    [Test]
    public async Task Credential_changes_preserve_client_isolation(CancellationToken cancellationToken)
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Zoho:ApiKey"] = "first";
        config["Zoho:ClientBaseUrl"] = "https://example.invalid/api/";

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(config);
        services.AddZohoOpenApiClientUtilAsScoped();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var util = scope.ServiceProvider.GetRequiredService<IZohoOpenApiClientUtil>();

        var first = await util.Get(cancellationToken);
        config["Zoho:ApiKey"] = "second";
        var second = await util.Get(cancellationToken);
        if (first == second || first != await util.Get("first", cancellationToken) || second != await util.Get("second", cancellationToken))
            throw new InvalidOperationException("Unexpected client after credential rotation.");

        await Parallel.ForAsync(0, 128, cancellationToken, async (index, token) =>
        {
            string url = $"https://example.invalid/api/{index % 8}";
            var client = await util.Get("first", url, token);
            if (client == first || client != await util.Get("first", url + "/", token) || client == await util.Get("second", url, token))
                throw new InvalidOperationException("Inconsistent endpoint normalization or credential isolation.");
        });
    }
}
