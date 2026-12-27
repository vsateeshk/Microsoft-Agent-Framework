using System.ComponentModel;
using ModelContextProtocol.Server;

[McpServerToolType]
public sealed class WarehouseInventoryTools
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<WarehouseStock>> Inventory =
        new Dictionary<string, IReadOnlyList<WarehouseStock>>(StringComparer.OrdinalIgnoreCase)
        {
            ["SKU-CH-42"] =
            [
                new WarehouseStock("WH-LAX", "Los Angeles", 24, 2.5m),
                new WarehouseStock("WH-PHX", "Phoenix", 80, 3.0m),
                new WarehouseStock("WH-DAL", "Dallas", 56, 4.5m)
            ],
            ["SKU-CO-17"] =
            [
                new WarehouseStock("WH-SEA", "Seattle", 18, 3.0m),
                new WarehouseStock("WH-DEN", "Denver", 62, 5.0m),
                new WarehouseStock("WH-CHI", "Chicago", 45, 6.5m)
            ]
        };

    [McpServerTool, Description("Read current synthetic inventory by SKU and the requested units at each fulfillment warehouse.")]
    public static IReadOnlyList<WarehouseStock> GetWarehouseInventory(
        [Description("Warehouse item SKU, such as SKU-CH-42.")] string sku,
        [Description("Units required to fulfill this order.")] int requestedUnits)
    {
        if (requestedUnits < 1)
            throw new ArgumentOutOfRangeException(nameof(requestedUnits), "Requested units must be positive.");

        return Inventory.TryGetValue(sku, out var stock)
            ? stock.Select(item => item with { AvailableUnits = item.AvailableUnits - requestedUnits }).ToArray()
            : [];
    }

    [McpServerTool, Description("List synthetic alternate warehouses that can fulfill an order, including incremental freight cost per unit.")]
    public static IReadOnlyList<WarehouseStock> FindAlternateWarehouses(
        [Description("Warehouse item SKU, such as SKU-CH-42.")] string sku,
        [Description("Units required to fulfill this order.")] int requestedUnits) =>
        GetWarehouseInventory(sku, requestedUnits)
            .Where(item => item.AvailableUnits >= 0)
            .OrderBy(item => item.IncrementalFreightPerUnit)
            .ToArray();

    [McpServerTool, Description("Read the current synthetic carrier service-level agreement for a carrier and lane.")]
    public static CarrierSlaSnapshot GetCarrierSla(
        [Description("Carrier code, such as BLUEWAVE or NORTHSTAR.")] string carrierCode,
        [Description("Lane identifier, such as PORT-LAX-PHX.")] string lane) =>
        new(carrierCode, lane, "98.5% on-time delivery target", "4 hours free port dwell, then $85 per container-hour", "Escalate material delays to carrier operations and retain timestamped port evidence.");
}

public sealed record WarehouseStock(string WarehouseId, string City, int AvailableUnits, decimal IncrementalFreightPerUnit);
public sealed record CarrierSlaSnapshot(string CarrierCode, string Lane, string OnTimeTarget, string PortDwellPenalty, string EscalationRule);
