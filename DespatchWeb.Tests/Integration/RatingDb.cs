using DespatchWeb.EntityClasses;
using Microsoft.Data.SqlClient;

namespace DespatchWeb.Tests.Integration;

/// <summary>
/// Opens the local SQL Server test database. Tests using it skip unless DESPATCH_AUTOTEST_CONNECTION is set,
/// and every test works inside a transaction that is rolled back.
/// </summary>
internal static class RatingDb
{
    public const string EnvVar = "DESPATCH_AUTOTEST_CONNECTION";

    public static readonly DateTime DaytimeWednesday = new(2026, 12, 2, 10, 0, 0);
    public static readonly DateTime NightWednesday = new(2026, 12, 2, 22, 0, 0);

    public static string? ConnectionString => Environment.GetEnvironmentVariable(EnvVar);

    public static void SkipUnlessConfigured() =>
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ConnectionString), $"{EnvVar} is not set.");

    public static async Task<SqlTransaction> BeginAsync()
    {
        var conn = new SqlConnection(ConnectionString);
        await conn.OpenAsync();
        return (SqlTransaction)await conn.BeginTransactionAsync();
    }

    public static async Task<int> SeedTForceAsync(SqlTransaction tx)
    {
        const int client = 2;
        await Exec(tx, """
            DECLARE @client int = 2, @fg int, @fs int, @dr int, @ag int, @lodging int, @tolls int, @ec int;
            INSERT AccessorialChargeGroups (GroupName) VALUES (N'AT TForce accessorials'); SET @ag = SCOPE_IDENTITY();
            INSERT AccessorialCharges (Name, ChargeType, BaseRate, DriverBaseRate, DistanceOverMiles, ApplyFuel, Active)
            VALUES (N'Lodging', 'flat', 125, 50, 365, 0, 1); SET @lodging = SCOPE_IDENTITY();
            INSERT AccessorialCharges (Name, ChargeType, ApplyFuel, Active) VALUES (N'Tolls', 'quote_based', 0, 1); SET @tolls = SCOPE_IDENTITY();
            INSERT AccessorialChargeGroupMembers (AccessorialChargeGroupId, AccessorialChargeId) VALUES (@ag, @lodging), (@ag, @tolls);
            INSERT ExtraCharges (ExtraChargeName, AfterHours, ApplyAfterHoursFuel, Active) VALUES (N'AT after hours 25', 25, 0, 1); SET @ec = SCOPE_IDENTITY();
            INSERT FuelSurchargeGroup (Name, CreatedBy, LastModifiedBy) VALUES (N'AT TForce 25/20', N'autotest', N'autotest');
            SET @fg = SCOPE_IDENTITY();
            INSERT tblFuelSurcharge (CreatedBy, LastModifiedBy, ClientID, Start, [End], Rate, Active, DriverFuelPercentage, Name, FuelSurchargeGroupID)
            VALUES (N'autotest', N'autotest', NULL, '2020-01-01', '2099-12-31', 0.25, 1, 0.20, N'AT 25/20', @fg);
            SET @fs = SCOPE_IDENTITY();
            INSERT FuelSurchargeGroupClient (FuelSurchargeGroupID, ClientID, CreatedBy) VALUES (@fg, @client, N'autotest');
            INSERT DistanceRates (DistanceRateName, VehicleSizeID, SpeedID, BaseCharge, BaseChargeDP, ApplyBaseChargeFuel, DistanceIncluded,
                PerDistanceUnit, PerDistanceUnitDP, ApplyDistanceFuel, CreatedBy, LastModifiedBy, Active, FuelSurchargeID, AccessorialChargeGroupId, ExtraChargeID)
            VALUES (N'AT TForce', 2, 1, 30, 0, 1, 15, 1.95, 0, 1, N'autotest', N'autotest', 1, @fs, @ag, @ec);
            SET @dr = SCOPE_IDENTITY();
            INSERT DistanceRateClient (DistanceRateID, ClientID, CreatedBy) VALUES (@dr, @client, N'autotest');
            UPDATE tucClient SET PPDRate = 0 WHERE ucclID = @client;
            UPDATE tblAfterHours SET Amount = 0;
            """);
        return client;
    }

    public static async Task<RateResult> QuoteAsync(SqlTransaction tx, int clientId, decimal miles, int speedId = 1, int vehicleSizeId = 2, DateTime? at = null)
    {
        await using var cmd = new SqlCommand("DD_stpGetExceleratorRates", tx.Connection, tx) { CommandType = System.Data.CommandType.StoredProcedure };
        var args = new (string Name, object Value)[]
        {
            ("@ClientID", clientId), ("@FromZipCode", 1000), ("@FromState", "CA"), ("@FromLat", 0m), ("@FromLong", 0m),
            ("@ToZipCode", 2000), ("@ToState", "CA"), ("@ToLat", 0m), ("@ToLong", 0m),
            ("@TotalDistance", miles), ("@TotalWeight", 10m), ("@Quantity", 1),
            ("@DateTime", at ?? DaytimeWednesday), ("@VehicleSizeID", vehicleSizeId)
        };
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync())
        {
            if (rd.GetInt32(rd.GetOrdinal("JobTypeID")) != speedId) continue;
            return new RateResult(
                rd.GetDecimal(rd.GetOrdinal("Rate")),
                rd.GetDecimal(rd.GetOrdinal("Fuel")),
                rd.GetString(rd.GetOrdinal("Notes")));
        }
        throw new InvalidOperationException($"No rate returned for speed {speedId}.");
    }

    public static Task ConfigureExtraStopSetAsync(SqlTransaction tx, bool useStopMileage, bool applyStopFuel = false) =>
        Exec(tx, $"UPDATE ExtraCharges SET ExtraStop = 37.5, ExtraStopDP = 18, ApplyExtraStopFuel = {(applyStopFuel ? 1 : 0)}, ApplyExtraStopCourierFuel = 0, UseStopMileage = {(useStopMileage ? 1 : 0)} WHERE ExtraChargeName = N'AT after hours 25'");

    public static Task RemoveExtraStopSetAsync(SqlTransaction tx) =>
        Exec(tx, "UPDATE DistanceRates SET ExtraChargeID = NULL WHERE DistanceRateName = N'AT TForce'");

    public static async Task<DD_fncJob_StopChargeBasisResult?> StopBasisAsync(SqlTransaction tx, int clientId, decimal miles = 100m, int speedId = 1, int vehicleSizeId = 2)
    {
        await using var cmd = new SqlCommand(
            "SELECT TOP 1 * FROM dbo.DD_fncJob_StopChargeBasis(@ClientID, 1000, N'CA', 0, 0, 2000, N'CA', 0, 0, @Miles, 10, 1, 0, 0, 0, @At, @Vehicle, 0, 0, 0, 0, NULL, NULL, 1, 0, NULL, @Speed)",
            tx.Connection, tx);
        cmd.Parameters.AddWithValue("@ClientID", clientId);
        cmd.Parameters.AddWithValue("@Miles", miles);
        cmd.Parameters.AddWithValue("@At", DaytimeWednesday);
        cmd.Parameters.AddWithValue("@Vehicle", vehicleSizeId);
        cmd.Parameters.AddWithValue("@Speed", speedId);
        await using var rd = await cmd.ExecuteReaderAsync();
        if (!await rd.ReadAsync()) return null;

        T? Get<T>(string name) where T : struct
        {
            var i = rd.GetOrdinal(name);
            return rd.IsDBNull(i) ? null : (T)Convert.ChangeType(rd.GetValue(i), typeof(T));
        }

        return new DD_fncJob_StopChargeBasisResult
        {
            ExtraStop = Get<decimal>("ExtraStop"),
            ExtraStopDP = Get<decimal>("ExtraStopDP"),
            ApplyExtraStopFuel = Get<bool>("ApplyExtraStopFuel"),
            ApplyExtraStopCourierFuel = Get<bool>("ApplyExtraStopCourierFuel"),
            UseStopMileage = Get<bool>("UseStopMileage"),
            HasSet = Get<bool>("HasSet"),
            RateID = Get<int>("RateID"),
            IsDistanceRate = Get<bool>("IsDistanceRate"),
            PerDistanceRate = Get<decimal>("PerDistanceRate"),
            DriverPerDistanceRate = Get<decimal>("DriverPerDistanceRate"),
            UseDistanceFuel = Get<bool>("UseDistanceFuel"),
            UseCourierDistanceFuel = Get<bool>("UseCourierDistanceFuel"),
            ExtraChargeID = Get<int>("ExtraChargeID"),
            FuelSurchargeID = Get<int>("FuelSurchargeID"),
            CourierFuelPercentage = Get<decimal>("CourierFuelPercentage"),
            Mfv = Get<decimal>("Mfv"),
            Ppd = Get<decimal>("Ppd")
        };
    }

    public static async Task<int> AnyJobAsync(SqlTransaction tx) =>
        Convert.ToInt32(await Scalar(tx, "SELECT TOP 1 ucjbID FROM tucJob ORDER BY ucjbID"));

    public static async Task<IReadOnlyList<JobCharge>> RateAccessorialsAsync(SqlTransaction tx, int jobId, decimal miles)
    {
        await Exec(tx, $"UPDATE tucJob SET TotalDistance = {miles.ToString(System.Globalization.CultureInfo.InvariantCulture)}, AccessorialChargeGroupId = (SELECT TOP 1 AccessorialChargeGroupId FROM DistanceRates WHERE DistanceRateName = N'AT TForce') WHERE ucjbID = {jobId}");
        await Exec(tx, $"EXEC DD_stpJob_ApplyDistanceAccessorials {jobId}");
        return await ReadChargesAsync(tx, jobId);
    }

    public static async Task<IReadOnlyList<JobCharge>> AddTollsAsync(SqlTransaction tx, int jobId, decimal amount)
    {
        await Exec(tx, $"DECLARE @t decimal(10,2), @c int = (SELECT AccessorialChargeId FROM AccessorialCharges WHERE Name = N'Tolls'); EXEC sp_AddJobAccessorial @JobId = {jobId}, @AccessorialChargeId = @c,@InputValue = {amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}, @ItemCount = 1, @AddedAtStage = 'dispatch', @UserName = N'autotest', @Notes = NULL, @NewJobTotal = @t OUTPUT, @SuppressResult = 1");
        return await ReadChargesAsync(tx, jobId);
    }

    private static async Task<IReadOnlyList<JobCharge>> ReadChargesAsync(SqlTransaction tx, int jobId)
    {
        await using var cmd = new SqlCommand(
            "SELECT ac.Name, jac.CalculatedAmount, jac.DriverCalculatedAmount FROM JobAccessorialCharges jac JOIN AccessorialCharges ac ON ac.AccessorialChargeId = jac.AccessorialChargeId WHERE jac.JobId = @j ORDER BY jac.JobAccessorialChargeId",
            tx.Connection, tx);
        cmd.Parameters.AddWithValue("@j", jobId);
        var list = new List<JobCharge>();
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync())
            list.Add(new JobCharge(rd.GetString(0), rd.IsDBNull(1) ? null : rd.GetDecimal(1), rd.IsDBNull(2) ? null : rd.GetDecimal(2)));
        return list;
    }

    private static async Task<object?> Scalar(SqlTransaction tx, string sql)
    {
        await using var cmd = new SqlCommand(sql, tx.Connection, tx);
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task Exec(SqlTransaction tx, string sql)
    {
        await using var cmd = new SqlCommand(sql, tx.Connection, tx);
        await cmd.ExecuteNonQueryAsync();
    }
}

internal sealed record JobCharge(string Name, decimal? Amount, decimal? DriverAmount);

internal sealed record RateResult(decimal Total, decimal Fuel, string Notes);
