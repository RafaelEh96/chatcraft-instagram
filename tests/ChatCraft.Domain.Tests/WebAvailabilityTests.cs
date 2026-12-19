using System.Net;
using System.Text.RegularExpressions;
using ChatCraft.Web;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ChatCraft.Domain.Tests;

public sealed class WebAvailabilityTests
{
    [Fact]
    public async Task InteractiveScriptAndLoginAssetsAreServedWithoutAuthentication()
    {
        await using var web = new WebApplicationFactory<WebProgram>();
        using var browser = web.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var page = await browser.GetStringAsync("/");
        var script = Regex.Match(page, """<script src="([^"]*_framework/blazor\.web[^"]*\.js)" """.Trim()).Groups[1].Value;
        Assert.NotEmpty(script);
        using var response = await browser.GetAsync(script);
        response.EnsureSuccessStatusCode();
        Assert.Contains("javascript", response.Content.Headers.ContentType?.MediaType ?? "");
        foreach (var path in new[] { "/css/entry.css", "/mark.svg", "/orbit.svg" })
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task ApiOutageDoesNotBlockPublicPagesOrTreatOperatorAsLoggedOut()
    {
        await using var web = new WebApplicationFactory<WebProgram>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddHttpClient("api")
                .ConfigurePrimaryHttpMessageHandler(() => new OfflineApi())));
        using var browser = web.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        browser.DefaultRequestHeaders.Add("Cookie", "chatcraft.session=unverified");
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await browser.GetAsync("/painel")).StatusCode);
    }

    private sealed class OfflineApi : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => throw new HttpRequestException("API offline");
    }
}
