namespace DespatchWeb.Constants;

/// <summary>
/// The DespatchWeb dashboard keys in the DF-Admin feature catalogue
/// (<c>dbo.Feature</c>), seeded by dbmigrationsv2 under the
/// <see cref="DespatchWebTile"/> hub tile. These are the surfaces DF Admin can
/// show or hide per client type; each one pairs with a nav item in
/// <c>components/common/side-nav/SideNav.tsx</c> and a route in
/// <c>routes/routeTable.ts</c>.
///
/// Keys must match the catalogue exactly — a key with no
/// <c>ClientTypeFeature</c> row is invisible, not broken, so a typo here reads
/// as "DF Admin turned it off".
/// </summary>
public static class DashboardFeatureKeys
{
    /// <summary>Tier-1 tile every DespatchWeb dashboard hangs off.</summary>
    public const string DespatchWebTile = "hub-tile-despatchweb";

    public const string Dispatch = "dw-dispatch";
    public const string Nationwide = "dw-nationwide";
    public const string Overview = "dw-overview";
    public const string TaskDashboard = "dw-task-dashboard";
    public const string JobSearch = "dw-job-search";
    public const string RecurringJobs = "dw-recurring-jobs";
    public const string CourierMap = "dw-courier-map";
    public const string DriverManagement = "dw-driver-management";

    /// <summary>
    /// Role verb (not a dashboard): see which drivers are behind on minimum hourly top-up and by how much.
    /// Fail closed, own explicit RolePermission row only. Never exposes rates or minimum hours.
    /// </summary>
    public const string DriverEarningsStatus = "dw-driver-earnings-status";

    /// <summary>Role verb: record that a driver finished early, disappeared or broke down. Fail closed.</summary>
    public const string DriverEarlyFinish = "dw-driver-early-finish";

    /// <summary>Role verb: book a return to sender from a job on the dispatch board. Fail closed.</summary>
    public const string BookReturn = "dw-book-return";

    /// <summary>Feature.ReleaseStatus value that lets a feature reach a tenant.</summary>
    public const string LiveReleaseStatus = "Live";
}
