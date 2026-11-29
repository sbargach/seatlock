using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Seatlock.Api.Tests.Infrastructure;

namespace Seatlock.Api.Tests;

// Runs without a database: outside Development the app doesn't touch SQL Server on startup.
// The connection string points at a port where nothing listens.
public class HealthWithoutDatabaseTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.WithWebHostBuilder(b => b
        .UseEnvironment("Testing")
        .UseSetting("ConnectionStrings:Seatlock", "Server=127.0.0.1,1;Database=nope;Connect Timeout=2;TrustServerCertificate=True"))
        .CreateClient();

    [Fact]
    public async Task Live_is_healthy_even_without_a_database()
    {
        var response = await _client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ready_is_unhealthy_without_a_database()
    {
        var response = await _client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync());
    }
}

[Collection(DatabaseCollection.Name)]
public class HealthWithDatabaseTests(SeatlockApiFixture api)
{
    [Fact]
    public async Task Ready_is_healthy_when_the_database_is_reachable()
    {
        var response = await api.CreateClient().GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
