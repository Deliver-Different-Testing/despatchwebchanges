#nullable enable

using DespatchWeb.Models;

namespace DespatchWeb.Interfaces;

/// <summary>
/// Resolves a job's POD media across its whole family, because the courier device writes signatures
/// and photos against the leg it completed rather than the parent the client holds.
/// </summary>
public interface IPodMediaService
{
    /// <summary>
    /// Delivery media is the final-mile (DEL) leg's only, or the requested job's own when the family has no DEL leg.
    /// </summary>
    /// <param name="jobId">The job the caller asked about.</param>
    /// <param name="year">Fallback year for a leg that carries no timestamp of its own. 0 to skip.</param>
    /// <param name="month">Fallback month for a leg that carries no timestamp of its own.</param>
    Task<IReadOnlyList<S3PhotoInfo>> GetDeliveryMediaAsync(int jobId, int year, int month);

    /// <inheritdoc cref="GetDeliveryMediaAsync"/>
    Task<IReadOnlyList<S3PhotoInfo>> GetPickupMediaAsync(int jobId, int year, int month);

    /// <summary>The collection (LHP) leg's pickup time for a parent job; null when it has no collection leg or time.</summary>
    Task<DateTime?> GetCollectionPickUpTimeAsync(int jobId);
}
