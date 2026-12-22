using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Client;
using Volvo.MCP.Configuration;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Volvo.MCP.Authentication;

/// <summary>Volvo ID, as OpenIddict's client knows it: both transports refresh Volvo access tokens through it.</summary>
internal static class VolvoId
{
    /// <summary>The name of the Volvo ID registration of OpenIddict's client.</summary>
    public const string ProviderName = "VolvoId";

    /// <summary>
    /// Registers OpenIddict's client with Volvo ID: it reads Volvo ID's endpoints from its discovery document and
    /// refreshes tokens with the application's client credentials. The http server adds the sign-in on top.
    /// </summary>
    public static void AddVolvoId(this IServiceCollection services)
    {
        services.AddOpenIddict().AddClient(options =>
        {
            options.AllowRefreshTokenFlow();
            // OpenIddict needs keys to start; they only protect the http server's sign-in state.
            options.AddEphemeralEncryptionKey(SecurityAlgorithms.Aes256KW)
                .AddSigningKey(new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)));
            options.UseSystemNetHttp();
        });

        services.AddOptions<OpenIddictClientOptions>().Configure<IOptions<VolvoOptions>>((options, volvo) =>
        {
            // Without these settings there is nothing to refresh with; the http server reports them at startup.
            if (!Uri.TryCreate(volvo.Value.VolvoIdIssuer, UriKind.Absolute, out var issuer) || !volvo.Value.HasClientCredentials)
                return;

            options.Registrations.Add(new OpenIddictClientRegistration
            {
                ProviderName = ProviderName,
                Issuer = issuer,
                ClientId = volvo.Value.ClientId,
                ClientSecret = volvo.Value.ClientSecret,
                ClientAuthenticationMethods = { ClientAuthenticationMethods.ClientSecretBasic },
                // Volvo ID offers pushed authorization requests, which OpenIddict would otherwise use: keep the plain
                // redirect that Volvo applications are known to work with.
                DisablePushedAuthorizationRequests = true,
            });
        });
    }
}
