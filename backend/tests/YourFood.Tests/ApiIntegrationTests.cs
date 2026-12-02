using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using YourFood.Application.DTOs;
using YourFood.Domain.Enums;
using YourFood.Infrastructure.Persistence;
using Xunit;

namespace YourFood.Tests;

public class CustomApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = $"YourFoodIntegration_{Guid.NewGuid():N}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.RemoveAll(typeof(IDbContextOptionsConfiguration<YourFoodDbContext>));
            services.RemoveAll(typeof(DbContextOptions<YourFoodDbContext>));
            services.RemoveAll(typeof(YourFoodDbContext));
            services.AddDbContext<YourFoodDbContext>(options => options.UseInMemoryDatabase(_dbName));
        });
    }
}

public class ApiIntegrationTests : IClassFixture<CustomApiFactory>
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private readonly HttpClient _client;

    public ApiIntegrationTests(CustomApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Register_AsAdmin_IsBlockedWithForbidden()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            fullName = "Attacker",
            email = "attacker@yourfood.ai",
            password = "Password@123",
            role = "Admin"
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Login_And_Logout_RevokesRefreshToken()
    {
        var loginRes = await _client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "customer@yourfood.ai",
            password = "Customer@123"
        });
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
        var auth = await loginRes.Content.ReadFromJsonAsync<AuthTokenResponse>(JsonOpts);
        Assert.NotNull(auth);

        using var logoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout")
        {
            Content = JsonContent.Create(new { refreshToken = auth!.RefreshToken })
        };
        logoutReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var logoutRes = await _client.SendAsync(logoutReq);
        Assert.Equal(HttpStatusCode.NoContent, logoutRes.StatusCode);

        var refreshRes = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new
        {
            refreshToken = auth.RefreshToken
        });
        Assert.Equal(HttpStatusCode.Unauthorized, refreshRes.StatusCode);
    }

    [Fact]
    public async Task Customer_CannotAccessAdminPipelineJobs()
    {
        var loginRes = await _client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "customer@yourfood.ai",
            password = "Customer@123"
        });
        var auth = await loginRes.Content.ReadFromJsonAsync<AuthTokenResponse>(JsonOpts);

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/pipeline/jobs");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        var res = await _client.SendAsync(req);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_SupportsIdempotencyReplayAndConflictDetection()
    {
        var loginRes = await _client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "customer@yourfood.ai",
            password = "Customer@123"
        });
        var auth = await loginRes.Content.ReadFromJsonAsync<AuthTokenResponse>(JsonOpts);

        var stores = await _client.GetFromJsonAsync<List<StoreDto>>("/api/v1/stores?page=1&pageSize=2", JsonOpts);
        Assert.NotNull(stores);
        Assert.True(stores!.Count <= 2);

        var store = stores[0];
        var item = store.MenuItems[0];
        var idempotencyKey = Guid.NewGuid().ToString("N");

        var payload = new
        {
            storeId = store.Id,
            deliveryAddress = "Av. Paulista, 900",
            items = new[] { new { menuItemId = item.Id, quantity = 1 } }
        };

        using var firstReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(payload)
        };
        firstReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        firstReq.Headers.Add("Idempotency-Key", idempotencyKey);
        var firstRes = await _client.SendAsync(firstReq);
        Assert.Equal(HttpStatusCode.Created, firstRes.StatusCode);

        using var replayReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(payload)
        };
        replayReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        replayReq.Headers.Add("Idempotency-Key", idempotencyKey);
        var replayRes = await _client.SendAsync(replayReq);
        Assert.Equal(HttpStatusCode.Created, replayRes.StatusCode);
        Assert.True(replayRes.Headers.Contains("X-Idempotency-Replayed"));

        using var conflictReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders")
        {
            Content = JsonContent.Create(new
            {
                storeId = store.Id,
                deliveryAddress = "Outro Endereco Diferente",
                items = new[] { new { menuItemId = item.Id, quantity = 2 } }
            })
        };
        conflictReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        conflictReq.Headers.Add("Idempotency-Key", idempotencyKey);
        var conflictRes = await _client.SendAsync(conflictReq);
        Assert.Equal(HttpStatusCode.Conflict, conflictRes.StatusCode);
    }
}
