using FluentAssertions;
using SupportHub.Api.Middleware;

namespace SupportHub.Tests.Integration;

public class CorrelationIdTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly HttpClient _client;

    public CorrelationIdTests(CustomWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task RequestWithNoCorrelationIdHeader_GetsAFreshOneGeneratedAndReturnedInTheResponse()
    {
        var response = await _client.GetAsync("/health");

        response.Headers.TryGetValues(CorrelationIdMiddleware.HeaderName, out var values).Should().BeTrue();
        values!.Single().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task RequestWithAnExistingCorrelationIdHeader_RoundTripsTheSameValueBack()
    {
        var correlationId = $"test-corr-{Guid.NewGuid():N}";
        var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add(CorrelationIdMiddleware.HeaderName, correlationId);

        var response = await _client.SendAsync(request);

        response.Headers.TryGetValues(CorrelationIdMiddleware.HeaderName, out var values).Should().BeTrue();
        values!.Single().Should().Be(correlationId);
    }
}
