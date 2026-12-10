namespace Volvo.MCP.Authentication;

/// <summary>
/// Supplies the Volvo ID access token that <see cref="VolvoAuthenticationHandler"/> sends with every Volvo API request.
/// </summary>
/// <remarks>
/// <see cref="ConfiguredVolvoTokenSource"/> serves the single user configured in <c>appsettings.json</c>.
/// Other implementations can serve a token per signed-in user.
/// </remarks>
internal interface IVolvoTokenSource
{
    /// <summary>Returns a valid access token, refreshing it first when needed.</summary>
    /// <exception cref="VolvoAuthenticationException">No valid access token can be obtained.</exception>
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Reports that the Volvo API rejected <paramref name="rejectedToken"/>.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when the next call to <see cref="GetAccessTokenAsync"/> can return a different
    /// token, so retrying the request is worthwhile; otherwise <see langword="false"/>.
    /// </returns>
    bool Invalidate(string rejectedToken);
}
