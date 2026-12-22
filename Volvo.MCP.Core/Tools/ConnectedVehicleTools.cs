using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Volvo.Api.ConnectedVehicle;

namespace Volvo.MCP.Tools;

// ASP.NET Core brings a root "Windows" namespace; this name means the model.
using Windows = Volvo.Api.ConnectedVehicle.Windows;

/// <summary>Tools for the Volvo Connected Vehicle API: vehicle status and remote commands.</summary>
[McpServerToolType]
internal class ConnectedVehicleTools(ConnectedVehicleService service, DefaultVehicleResolver vehicles)
{
    private const string VinDescription = "Vehicle identification number (VIN). Leave empty to use the default vehicle: the configured one, or the only vehicle on the account.";
    private const string CommandNote =
        " The result's invokeStatus tells whether the vehicle carried it out (COMPLETED or DELIVERED) or why not " +
        "(e.g. VEHICLE_IN_SLEEP, CONNECTION_FAILURE, TIMEOUT, REJECTED).";

    // Vehicle

    [McpServerTool(Name = "list_vehicles", Title = "List vehicles", ReadOnly = true, OpenWorld = true)]
    [Description("Lists the VINs of the vehicles connected to the user's Volvo ID. Requires the conve:vehicle_relation scope.")]
    public async Task<IReadOnlyList<VehicleVin>> ListVehicles(CancellationToken cancellationToken = default) =>
        await service.ListVehiclesAsync(cancellationToken);

    [McpServerTool(Name = "get_vehicle_details", Title = "Get vehicle details", ReadOnly = true, OpenWorld = true)]
    [Description("Gets the vehicle's model, model year, colour, fuel type, battery capacity, specifications and image URLs. " +
                 "Requires the conve:vehicle_relation scope.")]
    public async Task<VehicleDetails> GetVehicleDetails(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetVehicleDetailsAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    // Status

    [McpServerTool(Name = "get_doors_and_locks", Title = "Get door and lock status", ReadOnly = true, OpenWorld = true)]
    [Description("Gets whether the vehicle is locked, and whether each door, the hood, the tailgate and the tank lid is open, closed or ajar. " +
                 "Requires the conve:doors_status and conve:lock_status scopes.")]
    public async Task<Doors> GetDoorsAndLocks(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetDoorsAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "get_windows", Title = "Get window status", ReadOnly = true, OpenWorld = true)]
    [Description("Gets whether each window and the sunroof is open, closed or ajar. Requires the conve:windows_status scope.")]
    public async Task<Windows> GetWindows(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetWindowsAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "get_tyre_status", Title = "Get tyre pressure status", ReadOnly = true, OpenWorld = true)]
    [Description("Gets the tyre pressure warning of each tyre (NO_WARNING, LOW_PRESSURE, VERY_LOW_PRESSURE or HIGH_PRESSURE). " +
                 "Requires the conve:tyre_status scope.")]
    public async Task<Tyres> GetTyreStatus(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetTyresAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "get_light_warnings", Title = "Get exterior light warnings", ReadOnly = true, OpenWorld = true)]
    [Description("Gets failure warnings for each exterior light (brake, fog, position, beam, daytime running, turn indicator, " +
                 "registration plate, side marker, hazard and reverse lights). Requires the conve:warnings scope.")]
    public async Task<ExteriorWarnings> GetLightWarnings(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetWarningsAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "get_service_diagnostics", Title = "Get service diagnostics", ReadOnly = true, OpenWorld = true)]
    [Description("Gets service warnings and what triggered them, the distance, time and engine hours until the next service, " +
                 "and the washer fluid level warning. Requires the conve:diagnostics_workshop scope.")]
    public async Task<Diagnostics> GetServiceDiagnostics(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetDiagnosticsAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "get_engine_diagnostics", Title = "Get engine diagnostics", ReadOnly = true, OpenWorld = true)]
    [Description("Gets the engine oil level and coolant level warnings. Requires the conve:diagnostics_engine_status scope.")]
    public async Task<EngineDiagnostics> GetEngineDiagnostics(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetEngineDiagnosticsAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "get_engine_status", Title = "Get engine status", ReadOnly = true, OpenWorld = true)]
    [Description("Gets whether the engine is RUNNING or STOPPED. Requires the conve:engine_status scope.")]
    public async Task<EngineStatusResponse> GetEngineStatus(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetEngineStatusAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "get_brake_status", Title = "Get brake fluid status", ReadOnly = true, OpenWorld = true)]
    [Description("Gets the brake fluid level warning. Requires the conve:brake_status scope.")]
    public async Task<BrakeStatus> GetBrakeStatus(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetBrakeStatusAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "get_fuel_and_battery_level", Title = "Get fuel and battery level", ReadOnly = true, OpenWorld = true)]
    [Description("Gets the remaining fuel in litres and/or the battery charge level in percent, depending on the powertrain. " +
                 "Requires the conve:fuel_status and conve:battery_charge_level scopes. " +
                 "For range and charging details of an electric car, use get_energy_state.")]
    public async Task<FuelAndBattery> GetFuelAndBatteryLevel(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetFuelAmountAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "get_odometer", Title = "Get odometer", ReadOnly = true, OpenWorld = true)]
    [Description("Gets the vehicle's odometer reading. Requires the conve:odometer_status scope.")]
    public async Task<OdometerReading> GetOdometer(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetOdometerAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "get_trip_statistics", Title = "Get trip statistics", ReadOnly = true, OpenWorld = true)]
    [Description("Gets trip statistics: average energy and fuel consumption (overall, since the automatic trip meter reset and " +
                 "since the last charge), distance to empty battery and tank, average speeds and both trip meters. " +
                 "Requires the conve:trip_statistics scope.")]
    public async Task<Statistics> GetTripStatistics(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetStatisticsAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    // Commands

    [McpServerTool(Name = "list_available_commands", Title = "List available commands", ReadOnly = true, OpenWorld = true)]
    [Description("Lists the remote commands this vehicle supports (e.g. LOCK, UNLOCK, CLIMATIZATION_START, HONK_AND_FLASH). " +
                 "Requires the conve:commands scope.")]
    public async Task<IReadOnlyList<AvailableCommand>> ListAvailableCommands(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.ListCommandsAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "get_command_accessibility", Title = "Check if the vehicle can receive commands", ReadOnly = true, OpenWorld = true)]
    [Description("Checks whether the vehicle can currently receive remote commands, and if not why " +
                 "(NO_INTERNET, POWER_SAVING_MODE or CAR_IN_USE). Requires the conve:command_accessibility scope.")]
    public async Task<CommandAccessibility> GetCommandAccessibility(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.GetCommandAccessibilityAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "lock_vehicle", Title = "Lock the vehicle", Idempotent = true, OpenWorld = true)]
    [Description("Locks the vehicle's doors. With reducedGuard, the interior motion and tilt sensors of the alarm stay off " +
                 "(e.g. when a pet stays inside; not available on older cars without Android-based infotainment). " +
                 "Requires the conve:lock scope." + CommandNote)]
    public async Task<CommandResult> LockVehicle(
        [Description(VinDescription)] string? vin = null,
        [Description("Lock with reduced guard, leaving the alarm's interior sensors off.")] bool reducedGuard = false,
        CancellationToken cancellationToken = default) =>
        await service.LockAsync(await vehicles.ResolveAsync(vin, cancellationToken), reducedGuard, cancellationToken);

    [McpServerTool(Name = "unlock_vehicle", Title = "Unlock the vehicle", Destructive = true, OpenWorld = true)]
    [Description("Unlocks the vehicle so it can be opened, leaving it unsecured. Only call this when the user explicitly asks " +
                 "to unlock. If no door is opened in time (readyToUnlockUntil seconds), the vehicle locks again. " +
                 "Requires the conve:unlock scope." + CommandNote)]
    public async Task<CommandResult> UnlockVehicle(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.UnlockAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "honk", Title = "Honk the horn", OpenWorld = true)]
    [Description("Honks the vehicle's horn, e.g. to find it in a car park. Requires the conve:honk_flash scope." + CommandNote)]
    public async Task<CommandResult> Honk(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.HonkAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "flash_lights", Title = "Flash the lights", OpenWorld = true)]
    [Description("Flashes the vehicle's exterior lights, e.g. to find it in a car park. Requires the conve:honk_flash scope." + CommandNote)]
    public async Task<CommandResult> FlashLights(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.FlashAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "honk_and_flash", Title = "Honk and flash", OpenWorld = true)]
    [Description("Honks the horn and flashes the exterior lights at the same time. Requires the conve:honk_flash scope." + CommandNote)]
    public async Task<CommandResult> HonkAndFlash(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.HonkAndFlashAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "start_climatisation", Title = "Start climatisation", Idempotent = true, OpenWorld = true)]
    [Description("Starts pre-conditioning the cabin (heating or cooling) with the vehicle's climate settings. " +
                 "Requires the conve:climatization_start_stop scope." + CommandNote)]
    public async Task<CommandResult> StartClimatisation(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.StartClimatisationAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "stop_climatisation", Title = "Stop climatisation", Idempotent = true, OpenWorld = true)]
    [Description("Stops cabin pre-conditioning. Requires the conve:climatization_start_stop scope." + CommandNote)]
    public async Task<CommandResult> StopClimatisation(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.StopClimatisationAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);

    [McpServerTool(Name = "start_engine", Title = "Start the engine remotely", OpenWorld = true)]
    [Description("Starts the combustion engine remotely for a number of minutes. Not supported by fully electric cars " +
                 "such as the EX30 (use start_climatisation instead). Requires the conve:engine_start_stop scope." + CommandNote)]
    public async Task<CommandResult> StartEngine(
        [Description("How long the engine runs, in minutes (0-15).")] int runtimeMinutes = ConnectedVehicleService.MaxEngineRuntimeMinutes,
        [Description(VinDescription)] string? vin = null,
        CancellationToken cancellationToken = default)
    {
        if (runtimeMinutes is < 0 or > ConnectedVehicleService.MaxEngineRuntimeMinutes)
            throw new McpException($"The engine runtime must be between 0 and {ConnectedVehicleService.MaxEngineRuntimeMinutes} minutes.");
        return await service.StartEngineAsync(await vehicles.ResolveAsync(vin, cancellationToken), runtimeMinutes, cancellationToken);
    }

    [McpServerTool(Name = "stop_engine", Title = "Stop the engine remotely", Idempotent = true, OpenWorld = true)]
    [Description("Stops a remotely started engine. Requires the conve:engine_start_stop scope." + CommandNote)]
    public async Task<CommandResult> StopEngine(
        [Description(VinDescription)] string? vin = null, CancellationToken cancellationToken = default) =>
        await service.StopEngineAsync(await vehicles.ResolveAsync(vin, cancellationToken), cancellationToken);
}
