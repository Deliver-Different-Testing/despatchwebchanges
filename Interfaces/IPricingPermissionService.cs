namespace DespatchWeb.Interfaces;

/// <summary>
/// Service for validating pricing-related permissions for the current user.
/// </summary>
public interface IPricingPermissionService
{
    /// <summary>
    /// Checks if the current user has permission to modify job prices.
    /// </summary>
    Task<bool> CanModifyPricesAsync();

    /// <summary>
    /// Checks if the current user has permission to use a specific pricing mode.
    /// </summary>
    /// <param name="pricingMode">The pricing mode to check (recalculate, base, gross).</param>
    Task<bool> CanUsePricingModeAsync(string pricingMode);

    /// <summary>
    /// Checks if the current user has permission to perform bulk price updates.
    /// </summary>
    Task<bool> CanBulkUpdatePricesAsync();

    /// <summary>
    /// Checks if the current user has permission to modify price breakdowns.
    /// </summary>
    Task<bool> CanModifyPriceBreakdownAsync();

    /// <summary>
    /// Checks if the current user has permission to export/download reports containing pricing
    /// (job search export, client jobs report, price detail report). False for a network partner.
    /// </summary>
    Task<bool> CanExportPricingAsync();

    /// <summary>
    /// Checks if the current user may pull the internal copy of a report (change log and reasons).
    /// Staff only (Tenant or DF Admin client type).
    /// </summary>
    Task<bool> CanExportInternalPricingAsync();

    /// <summary>
    /// Checks that every client the caller asked a report for is one they may see. Staff may ask for any client.
    /// A customer contact may only name clients they have access to; naming none is allowed (the job filters scope it).
    /// </summary>
    Task<bool> CanReportOnClientsAsync(IReadOnlyCollection<int> clientIds);
    /// <summary>
    /// Validates that the current user has access to a specific job.
    /// Throws UnauthorizedAccessException if access is denied.
    /// </summary>
    /// <param name="jobId">The job ID to validate access for.</param>
    Task ValidateJobAccessAsync(int jobId);

    /// <summary>
    /// Validates that the current user has access to multiple jobs.
    /// Returns the list of job IDs the user does NOT have access to.
    /// </summary>
    /// <param name="jobIds">The list of job IDs to validate access for.</param>
    /// <returns>List of inaccessible job IDs (empty if all accessible).</returns>
    Task<IReadOnlyList<int>> ValidateJobsAccessAsync(IReadOnlyList<int> jobIds);

    /// <summary>
    /// Validates that the pricing mode is a valid, allowed value.
    /// Throws ArgumentException if the mode is invalid.
    /// </summary>
    /// <param name="pricingMode">The pricing mode to validate.</param>
    void ValidatePricingMode(string pricingMode);
}
