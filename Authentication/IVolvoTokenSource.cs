namespace Volvo.MCP.Authentication;

/// <summary>
/// Supplies the Volvo ID access token that <see cref="VolvoAuthenticationHandler"/> sends with every Volvo API request.
/// </summary>
internal interface IVolvoTokenSource
{
    /// <summary>Returns a valid access token, refreshing it first when needed.</summary>
    /// <exception cref="VolvoAuthenticationException">No valid access token can be obtained.</exception>
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Reports that the Volvo API rejected <paramref name="rejectedToken"/>: the next call to
    /// <see cref="GetAccessTokenAsync"/> refreshes it, or says why it cannot.
    /// </summary>
    void Invalidate(string rejectedToken);
}
