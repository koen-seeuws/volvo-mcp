using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Volvo.MCP.Models.EnergyDeviceModels;

/// <summary>Request body of <c>POST /energy-device/v1/wallbox/{wallboxId}/chargingSchedule</c>.</summary>
/// <param name="Start">Schedule start; the periods apply in sequence from this time.</param>
/// <param name="Periods">Ordered charging limits and their durations, all in the same unit.</param>
/// <param name="ScheduleId">Identifier of the schedule; null lets the API generate one.</param>
public sealed record ApplyChargingScheduleRequest(
    DateTimeOffset Start,
    IReadOnlyList<ChargingPeriod> Periods,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] ChargingScheduleId? ScheduleId);

public sealed record ChargingScheduleId(string? Value);

/// <summary>A charging limit that applies for <see cref="Duration"/>. The <c>$type</c> discriminator selects the unit.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(AmperePeriod), "AmperePeriod")]
[JsonDerivedType(typeof(WattPeriod), "WattPeriod")]
public abstract record ChargingPeriod(TimeSpan Duration);

/// <summary>A charging current limit, in ampere.</summary>
public sealed record AmperePeriod(float Ampere, TimeSpan Duration) : ChargingPeriod(Duration);

/// <summary>A charging power limit, in watt.</summary>
public sealed record WattPeriod(float Watt, TimeSpan Duration) : ChargingPeriod(Duration);

/// <summary>Unit of the limits in a charging schedule.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChargingLimitUnit>))]
public enum ChargingLimitUnit
{
    [Description("Limits are charging currents in ampere.")] Ampere,
    [Description("Limits are charging power in watt.")] Watt,
}

/// <summary>One period of a charging schedule, as given to the charging schedule tool.</summary>
public sealed record ChargingSchedulePeriodInput(
    [property: Description("Charging limit for this period, in the schedule's unit (ampere or watt).")] float Limit,
    [property: Description("How long this period lasts, in minutes.")] int DurationMinutes);
