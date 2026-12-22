using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Client;
using Volvo.MCP.Authentication;
using Volvo.MCP.Configuration;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Volvo.MCP.Hosting;

/// <summary>
/// <c>Volvo.MCP.Stdio login</c>: signs in with Volvo ID in the browser and keeps the refresh token in the token cache,
/// where the server finds it. Volvo ID sends the browser back to <see cref="VolvoStdioOptions.LoginRedirectUri"/>,
/// on which OpenIddict listens while the sign-in lasts.
/// </summary>
internal static class StdioLogin
{
    public const string Command = "login";

    /// <summary>Adds the browser sign-in to what the login shares with the server (see Program.cs).</summary>
    /// <exception cref="InvalidOperationException"><see cref="VolvoStdioOptions.LoginRedirectUri"/> cannot be listened on.</exception>
    public static void AddLogin(this HostApplicationBuilder builder)
    {
        // The terminal shows what the login writes; the libraries' step-by-step logs would bury it.
        foreach (var category in new[] { "Microsoft", "OpenIddict", "System.Net.Http" })
            builder.Logging.AddFilter(category, LogLevel.Warning);

        // Read here rather than through options: OpenIddict needs the port before the host starts.
        var stdio = new VolvoStdioOptions();
        builder.Configuration.GetSection(VolvoStdioOptions.SectionName).Bind(stdio);
        VolvoStdioOptions.ApplyDefaults(stdio);
        var redirectUri = Uri.TryCreate(stdio.LoginRedirectUri, UriKind.Absolute, out var uri) && uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp
            ? uri
            : throw new InvalidOperationException(
                $"Volvo:LoginRedirectUri must be a http://localhost address with a port, such as {VolvoStdioOptions.DefaultLoginRedirectUri}.");

        builder.Services.AddOpenIddict().AddClient(options =>
        {
            options.AllowAuthorizationCodeFlow();
            // The browser comes back to a web server OpenIddict runs on the redirect URI's port during the sign-in.
            options.UseSystemIntegration()
                .DisableActivationHandling()
                .DisableActivationRedirection()
                .DisablePipeServer()
                .EnableEmbeddedWebServer()
                .UseSystemBrowser()
                .SetAllowedEmbeddedWebServerPorts(redirectUri.Port);
        });
        builder.Services.AddOptions<OpenIddictClientOptions>().Configure(options =>
        {
            if (options.Registrations.SingleOrDefault(r => r.ProviderName == VolvoId.ProviderName) is not { } registration)
                return;
            registration.RedirectUri = redirectUri;
            registration.Scopes.UnionWith(stdio.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        });
    }

    /// <summary>Runs the sign-in; returns the process exit code.</summary>
    public static async Task<int> RunAsync(IHost host, TextWriter output, CancellationToken cancellationToken = default)
    {
        var volvo = host.Services.GetRequiredService<IOptions<VolvoOptions>>().Value;
        var store = host.Services.GetRequiredService<ConfiguredRefreshTokenStore>();
        if (!volvo.HasClientCredentials)
        {
            await output.WriteLineAsync("Set Volvo:ClientId and Volvo:ClientSecret to your Volvo application's credentials first.");
            return 1;
        }
        if (store.CachePath is null)
        {
            await output.WriteLineAsync("Volvo:TokenCachePath is empty, so there is nowhere to keep the sign-in. Remove it to use the default file.");
            return 1;
        }

        await host.StartAsync(cancellationToken);
        try
        {
            var volvoId = host.Services.GetRequiredService<OpenIddictClientService>();
            await output.WriteLineAsync("Opening your browser to sign in with Volvo ID…");
            var challenge = await volvoId.ChallengeInteractivelyAsync(new()
            {
                ProviderName = VolvoId.ProviderName,
                CancellationToken = cancellationToken,
            });
            var result = await volvoId.AuthenticateInteractivelyAsync(new()
            {
                Nonce = challenge.Nonce,
                CancellationToken = cancellationToken,
            });

            if (string.IsNullOrEmpty(result.RefreshToken))
            {
                await output.WriteLineAsync("Volvo ID did not return a refresh token, so the server could not keep you signed in.");
                return 1;
            }

            store.Save(result.RefreshToken);
            var who = result.Principal.FindFirst(Claims.Email)?.Value ?? result.Principal.FindFirst(Claims.Subject)?.Value;
            await output.WriteLineAsync($"Signed in{(who is null ? "" : $" as {who}")}. The refresh token is kept in {store.CachePath}.");
            return 0;
        }
        catch (OpenIddictExceptions.ProtocolException ex)
        {
            await output.WriteLineAsync($"The sign-in failed: {ex.ErrorDescription ?? ex.Error}");
            return 1;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await output.WriteLineAsync("The sign-in took too long and was stopped. Run login again.");
            return 1;
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }
}
