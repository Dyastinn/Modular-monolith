using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Yasda.Web.Services;

namespace Yasda.Web.UnitTests;

// Who the browser app thinks is signed in comes from one call to /api/auth/me. These tests answer it with a fake server.
public class CookieAuthenticationStateProviderTests
{
    private sealed class FakeServer(HttpStatusCode status, object? body = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = new HttpResponseMessage(status);
            if (body is not null)
                response.Content = JsonContent.Create(body);
            return Task.FromResult(response);
        }
    }

    private static CookieAuthenticationStateProvider ProviderFor(HttpStatusCode status, object? body = null)
    {
        var http = new HttpClient(new FakeServer(status, body)) { BaseAddress = new Uri("http://localhost/") };
        return new CookieAuthenticationStateProvider(http);
    }

    [Fact]
    public async Task A_signed_in_person_is_known_by_name_and_role()
    {
        var me = new CurrentUser(7, "agent@yasda.local", "Agnes Agent", "Agent", false);
        var provider = ProviderFor(HttpStatusCode.OK, me);

        var state = await provider.GetAuthenticationStateAsync();

        state.User.Identity!.IsAuthenticated.Should().BeTrue();
        provider.User!.Role.Should().Be("Agent");
    }

    [Fact]
    public async Task A_401_means_nobody_is_signed_in()
    {
        var provider = ProviderFor(HttpStatusCode.Unauthorized);

        var state = await provider.GetAuthenticationStateAsync();

        state.User.Identity!.IsAuthenticated.Should().BeFalse();
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task A_failed_answer_is_not_taken_for_signed_out(HttpStatusCode status)
    {
        var provider = ProviderFor(status);

        var ask = () => provider.GetAuthenticationStateAsync();

        await ask.Should().ThrowAsync<HttpRequestException>();
    }
}
