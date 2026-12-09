using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Helpers;

/// <summary>
/// Ids of the <c>PricingBreakdownType</c> rows the app sets itself (seeded and fixed in dbmigrationsv2). A line's type says
/// what the line is, so code never has to guess from <c>ChargeName</c>. Free-text lines get their type from the same
/// resolver the database uses (<see cref="ResolveAsync"/>); lines with a fixed role use these constants.
/// </summary>
public static class PricingBreakdownTypes
{
    public const int Accessorial = 22;
    public const int Manual = 24;
    public const int LegFuel = 27;

    /// <summary>
    /// The seeded <c>PricingBreakdownType</c> rows with <c>IsFuel = 1</c>: FUEL (26), LEG_FUEL (27) and one fuel type per
    /// fuelled parent (100 + the parent's id). Mirrors the table: a new fuel type added to it must be added here.
    /// </summary>
    private static readonly HashSet<int> FuelTypeIds =
        [26, 27, 101, 102, 103, 104, 105, 106, 107, 108, 110, 111, 112, 113, 114, 122];

    /// <summary>True when the type is a fuel type (counts as fuel in invoices and reports).</summary>
    public static bool IsFuelType(int typeId) => FuelTypeIds.Contains(typeId);

    /// <summary>
    /// The type for a free-text line name, from <c>dbo.PB_fncResolveType</c> (the one place a name is matched).
    /// Null for a blank name, and on any provider other than SQL Server (the function only exists there; a null type
    /// means "unknown, read the name").
    /// </summary>
    public static Task<int?> ResolveAsync(DbContext context, string chargeName, bool isAccessorial, CancellationToken ct = default) =>
        !context.Database.IsSqlServer()
            ? Task.FromResult<int?>(null)
            : context.Database
                .SqlQuery<int?>($"SELECT PricingBreakdownTypeId AS [Value] FROM dbo.PB_fncResolveType({chargeName}, {isAccessorial})")
                .FirstOrDefaultAsync(ct);
}

/// <summary>
/// Who set a breakdown line's <c>CostAmount</c>. A line with a source keeps its cost when the job is repriced
/// (<c>DD_InsertPricingBreakdown</c> puts it back on the re-created line).
/// </summary>
public static class PricingBreakdownCostSources
{
    /// <summary>A person typed the cost in (price component edit, driver pay adjustment).</summary>
    public const string Manual = "MANUAL";
}
