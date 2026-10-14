using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace TableMint.WebApi.Tests;

public sealed class ViteDevServerProxyTests
{
    [Fact]
    public async Task Page_requests_go_to_vite_and_backend_routes_stay_on_the_api()
    {
        await using var vite = new FakeVite();
        await vite.StartAsync();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Vite:DevServer", vite.Url);
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        var page = await client.GetAsync("/src/App.vue");
        var health = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("/src/App.vue", await page.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("healthy", await health.Content.ReadAsStringAsync());
        Assert.DoesNotContain("/health", vite.SeenPaths);
    }

    private sealed class FakeVite : IAsyncDisposable
    {
        private WebApplication? _app;
        public string Url { get; private set; } = "";
        public List<string> SeenPaths { get; } = [];

        public async Task StartAsync()
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            _app = builder.Build();
            _app.Run(async context =>
            {
                SeenPaths.Add(context.Request.Path.Value ?? "/");
                context.Response.ContentType = "text/plain";
                await context.Response.WriteAsync(context.Request.Path.Value ?? "/");
            });
            await _app.StartAsync();
            Url = _app.Urls.Single();
        }

        public async ValueTask DisposeAsync()
        {
            if (_app is not null)
            {
                await _app.DisposeAsync();
            }
        }
    }
}
