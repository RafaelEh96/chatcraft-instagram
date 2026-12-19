using System.Net;
using ChatCraft.Web;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ChatCraft.Domain.Tests;

public sealed class WebAvailabilityTests
{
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
