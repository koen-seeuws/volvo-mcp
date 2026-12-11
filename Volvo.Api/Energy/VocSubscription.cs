namespace Volvo.Api.Energy;

/// <summary>Response of <c>GET /energy/v2/vehicles/{vin}/voc-subscription</c>.</summary>
public sealed record VocSubscriptionResponse(VocSubscription? VocSubscription);

/// <summary>The vehicle's Volvo On Call subscription.</summary>
public sealed record VocSubscription(bool HasPremiumSubscription);
