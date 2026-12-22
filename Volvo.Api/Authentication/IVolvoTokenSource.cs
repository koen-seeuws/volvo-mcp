namespace Volvo.Api.Authentication;

/// <summary>
/// Supplies the Volvo ID access token sent with every Volvo API request. Register one before
/// <see cref="VolvoApiServiceCollectionExtensions.AddVolvoApi"/>'s clients are used.
/// </summary>
public interface IVolvoTokenSource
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
