using System.Net;
using System.Text.RegularExpressions;
using Gleanvolt.Providers.Contracts;
using Gleanvolt.Providers.Contracts.Weather;
using Gleanvolt.Providers.Server;
using Gleanvolt.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Gleanvolt.Web;
using Gleanvolt.Web.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Gleanvolt.Hosting.Tests;

/// <summary>
/// A plugin's page opened directly sends the browser to Gleanvolt's <c>/external/&lt;kind&gt;/page</c> for a ticket
/// (#472). Gleanvolt's side of it: behind the web login, and the login brings the browser back to that page. The real
/// composition, the real cookie authentication and the real endpoint; the provider is a raw hub client that says it has a page.
/// </summary>
public sealed class ExternalProviderPageLoginTests : IDisposable
{
    private const string Password = "s3cret";
    private const string Page = "/external/weather/page";

    private readonly string _data = Path.Combine(Path.GetTempPath(), "gleanvolt-page-login-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    [Fact]
    public async Task TheLoginSendsTheBrowserBackToThePluginPage()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        var anonymous = await client.GetAsync(Page);

        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        // The cookie handler answers with an absolute address on the host the request came to.
        Assert.Equal("/login?ReturnUrl=%2Fexternal%2Fweather%2Fpage", anonymous.Headers.Location!.PathAndQuery);

        var login = await client.GetAsync(anonymous.Headers.Location);
        var body = await login.Content.ReadAsStringAsync();
        var cookie = login.Headers.GetValues("Set-Cookie").First().Split(';')[0];
        var token = Regex.Match(body, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;

        using var post = new HttpRequestMessage(HttpMethod.Post, anonymous.Headers.Location)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "login",
                ["__RequestVerificationToken"] = token,
                ["Input.Password"] = Password,
            }),
        };
        post.Headers.Add("Cookie", cookie);
        var signedIn = await client.SendAsync(post);

        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal(Page, signedIn.Headers.Location!.PathAndQuery);

        // With the session, the page is the redirect to the plugin, ticket and all.
        using var page = new HttpRequestMessage(HttpMethod.Get, Page);
        page.Headers.Add("Cookie", signedIn.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("solax_auth=", StringComparison.Ordinal)).Split(';')[0]);
        var plugin = await client.SendAsync(page);

        Assert.Equal(HttpStatusCode.Redirect, plugin.StatusCode);
        Assert.StartsWith("http://localhost:8096/?gvticket=", plugin.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(
            UsableSite.Settings
                .Concat([
                    (Key: "Secrets:Directory", Value: (string?)_data),
                    (Key: "Tariff:Path", Value: (string?)Path.Combine(_data, "tariff.json")),
                    (Key: "Web:PasswordHash", Value: (string?)WebPasswordHasher.Hash(Password)),
                    (Key: "Web:RequireAuthentication", Value: (string?)"true"),
                    (Key: "Weather:Source", Value: (string?)"external"),
                ])
                .GroupBy(setting => setting.Key)
                .Select(group => new KeyValuePair<string, string?>(group.Key, group.Last().Value)));
        builder.Services.AddGleanvolt(builder.Configuration);
        builder.Services.RemoveAll<IHostedService>();

        var app = builder.Build();
        var web = app.Services.GetRequiredService<IOptions<WebOptions>>().Value;

        // What UseGleanvolt mounts, without the UI's static assets a test host has none of.
        app.MapGleanvoltWebUi(web);
        app.MapExternalProviders();
        app.MapExternalProviderPages().RequireAuthorization();
        await app.StartAsync();

        var token = await app.Services.GetRequiredService<IExternalProviders>().CreateTokenAsync();
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(app.GetTestServer().BaseAddress, WeatherContract.HubPath), options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
                options.HttpMessageHandlerFactory = _ => app.GetTestServer().CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();
        await connection.StartAsync();
        await connection.InvokeAsync<WeatherWelcome>("Hello", new ProviderHello("raw-client", "Raw client", "0.1", WeatherContract.Major, WeatherContract.Minor, PageUrl: new Uri("http://localhost:8096/")));

        return app;
    }
}
