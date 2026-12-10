namespace Volvo.MCP.Models.EnergyModels;

/// <summary>
/// One data point of the Energy API. Either a value (<see cref="Status"/> is <c>OK</c>) or an
/// error explaining why the value is unavailable (<see cref="Status"/> is <c>ERROR</c>).
/// </summary>
/// <param name="Status"><c>OK</c> when <see cref="Value"/> is set, <c>ERROR</c> otherwise.</param>
/// <param name="Value">The value, when available (null when <see cref="Status"/> is <c>ERROR</c>).</param>
/// <param name="Unit">Unit of the value, e.g. <c>percentage</c>, <c>km</c>, <c>minutes</c>, <c>mi</c>, <c>ampere</c> or <c>watts</c>.</param>
/// <param name="UpdatedAt">When the vehicle last reported the value.</param>
/// <param name="Code">Error code, e.g. <c>NOT_SUPPORTED</c>, when the value is unavailable.</param>
/// <param name="Message">Error description when the value is unavailable.</param>
public sealed record EnergyValue<T>(
    string? Status,
    T Value,
    string? Unit,
    DateTimeOffset? UpdatedAt,
    string? Code,
    string? Message);
