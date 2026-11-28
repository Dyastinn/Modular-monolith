using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Yasda.Shared.BuildingBlocks;

namespace Yasda.Integration.Tests;

// Every /api endpoint against every role. The endpoints are read from the running app itself, so a new endpoint is in the matrix the
// moment it exists: it has to require a sign-in (or be on the short list of open ones below), and a person whose role the endpoint
// doesn't allow is refused with 403 and a signed-out visitor with 401. Only the refusals are requested, so no request changes anything.
[Collection("Integration")]
public partial class SecurityMatrixTests(CustomWebAppFactory factory)
{
    // The sign-in, password and health pages are the only things a signed-out visitor may use.
    private static readonly string[] OpenEndpoints =
    [
        "/api/auth/login", "/api/auth/refresh", "/api/auth/forgotPassword", "/api/auth/resetPassword", "/api/auth/confirmEmail",
        "/api/auth/resendConfirmationEmail", "/api/errors", "/api/errors/", "/api/errors/{code}",
        // Open, and refused by its own filter: staff accounts are made by an Admin, never by self sign-up (see the test below).
        "/api/auth/register",
    ];

    private static readonly (string Role, string Email)[] People =
    [
        (Roles.Requester, "requester@yasda.local"), (Roles.Agent, "agent@yasda.local"), (Roles.TeamLead, "lead@yasda.local"),
        (Roles.KbEditor, "editor@yasda.local"), (Roles.Admin, "admin@yasda.local"),
    ];

    private sealed record ApiEndpoint(string Template, string Method, string[][] RoleSets, bool RequiresSignIn);

    private List<ApiEndpoint> Endpoints()
    {
        var source = factory.Services.GetRequiredService<EndpointDataSource>();
        var found = new List<ApiEndpoint>();
        foreach (var endpoint in source.Endpoints.OfType<RouteEndpoint>())
        {
            var template = endpoint.RoutePattern.RawText ?? "";
            if (!template.StartsWith("/api/", StringComparison.Ordinal)) continue;

            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
            if (methods.Count == 0) continue;
            var roleSets = RoleSetsOf(endpoint);
            var requiresSignIn = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Any() || endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>().Any();
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null) requiresSignIn = false;

            foreach (var method in methods)
                found.Add(new ApiEndpoint(template, method, roleSets, requiresSignIn));
        }
        return found;
    }

    // Each list is one restriction ("these roles only"); a person needs to be in every list the endpoint has.
    private static string[][] RoleSetsOf(RouteEndpoint endpoint)
    {
        var sets = new List<string[]>();
        foreach (var data in endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>())
        {
            if (!string.IsNullOrEmpty(data.Roles)) sets.Add(data.Roles.Split(',', StringSplitOptions.TrimEntries));
        }
        foreach (var policy in endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>())
        {
            foreach (var requirement in policy.Requirements.OfType<Microsoft.AspNetCore.Authorization.Infrastructure.RolesAuthorizationRequirement>())
                sets.Add(requirement.AllowedRoles.ToArray());
        }
        return sets.ToArray();
    }

    // A request like a browser's: JSON-bodied calls carry a content type. Without one a body-bound endpoint isn't even matched (the
    // router answers 404), so it would never reach the sign-in and role checks this matrix is about.
    private static HttpRequestMessage RequestFor(ApiEndpoint endpoint)
    {
        var request = new HttpRequestMessage(new HttpMethod(endpoint.Method), Address(endpoint.Template));
        if (endpoint.Method is "POST" or "PUT" or "PATCH")
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        return request;
    }

    private static string Address(string template)
    {
        return PlaceholderPattern().Replace(template, "1");
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex PlaceholderPattern();

    private static bool MayUse(ApiEndpoint endpoint, string role)
    {
        foreach (var set in endpoint.RoleSets)
        {
            if (!set.Contains(role)) return false;
        }
        return true;
    }

    [Fact]
    public void The_matrix_covers_the_whole_api()
    {
        var endpoints = Endpoints();

        endpoints.Count.Should().BeGreaterThan(80, "the API has dozens of endpoints; the matrix must really have read them");
        endpoints.Should().Contain(e => e.RoleSets.Length > 0, "some endpoints are for one role only");
    }

    [Fact]
    public async Task Self_sign_up_is_refused_even_though_the_identity_endpoint_is_open()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/register", new { email = "intruder@example.com", password = "Password123!" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void Every_api_endpoint_requires_a_sign_in_unless_it_is_on_the_short_list_of_open_ones()
    {
        var open = Endpoints().Where(e => !e.RequiresSignIn).Select(e => e.Template).Distinct().ToList();

        open.Should().BeSubsetOf(OpenEndpoints, "an endpoint nobody guards is a hole; if it really is meant to be open, say so in OpenEndpoints");
    }

    [Fact]
    public async Task A_signed_out_visitor_gets_401_from_every_guarded_endpoint()
    {
        var client = factory.CreateClient();
        var failures = new List<string>();

        foreach (var endpoint in Endpoints().Where(e => e.RequiresSignIn))
        {
            var response = await client.SendAsync(RequestFor(endpoint));
            if (response.StatusCode != HttpStatusCode.Unauthorized) failures.Add($"{endpoint.Method} {endpoint.Template} answered {(int)response.StatusCode}");
        }

        failures.Should().BeEmpty();
    }

    [Fact]
    public async Task A_person_whose_role_an_endpoint_does_not_allow_gets_403()
    {
        var failures = new List<string>();
        var refused = 0;
        foreach (var (role, email) in People)
        {
            var client = await factory.ClientFor(email);
            foreach (var endpoint in Endpoints().Where(e => e.RequiresSignIn && !MayUse(e, role)))
            {
                var response = await client.SendAsync(RequestFor(endpoint));
                refused++;
                if (response.StatusCode != HttpStatusCode.Forbidden) failures.Add($"{role}: {endpoint.Method} {endpoint.Template} answered {(int)response.StatusCode}");
            }
        }

        failures.Should().BeEmpty();
        refused.Should().BeGreaterThan(150, "most roles are refused by most role-restricted endpoints");
    }
}
