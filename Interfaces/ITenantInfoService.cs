#nullable enable
using System.Globalization;
using DespatchWeb.Models;
using TimeZone = DespatchWeb.EntityClasses.TimeZone;

namespace DespatchWeb.Interfaces;

public interface ITenantInfoService : IDisposable
{
    DateTime GetCurrentTenantTime();
    DateTime GetCurrentTimeFromTimeZone(TimeZone? timeZone);
    string FormatDateForTenant(DateTime? dateTime);
    int GetStaffId();

    /// <summary>
    /// The logged-in staff member's id, or null when there isn't one (absent,
    /// unparseable or non-positive claim). Prefer this over <see cref="GetStaffId"/>
    /// when the value is persisted: <c>0</c> resolves to no staff member and
    /// violates foreign keys such as <c>FK_JobDeliveryJourney_Staff</c>.
    /// </summary>
    int? GetStaffIdOrNull();
    string? GetCurrentTenantId();
    int GetContactId();
    bool IsUsTenant();

    /// <summary>
    /// True when the tenant is rated by the Excelerator (US) engine: a US tenant, or any tenant whose
    /// <c>tblSetting.UsesUrgentRating</c> is off (Australia). Re-rating, split pricing and the speed
    /// groupings follow this, not the country. Layout, dates and addresses still follow the country
    /// (<see cref="IsUsTenant"/>, <see cref="IsAuTenant"/>): an AU address is laid out like a NZ one.
    /// </summary>
    bool UsesUsRating();

    /// <summary>The tenant country's culture, for money and dates shown to people. The container's own culture is invariant.</summary>
    CultureInfo GetCulture();

    /// <summary>True when the tenant's country code is "AU".</summary>
    bool IsAuTenant();

    /// <summary>
    /// tucClient.ClientTypeId for the logged-in user, stamped on the JWT at
    /// Hub login (Phase 5+ data-scope). 1=Internal, 2=Customer, 3=NetworkPartner,
    /// 4=Tenant, 5=DFRNTAdmin, 6=ConnectedTenant. Null when the claim is absent
    /// (couriers / pre-claim sessions). Use this for the canonical NP check
    /// rather than inferring from NpAgentId.
    /// </summary>
    int? GetClientTypeId();

    /// <summary>
    /// True when the <c>ClientTypeId</c> claim is missing from the cookie
    /// entirely (pre-2026-06-03 Hub sessions). Distinguishes "claim absent →
    /// fall back to DB lookup" from "claim present but empty/unparseable".
    /// </summary>
    bool ClientTypeIdClaimAbsent { get; }

    /// <summary>
    /// tucClient.NpAgentId for the logged-in user, stamped on the JWT at
    /// Hub login. Lets NP-scoped surfaces apply a WHERE NpAgentId = &lt;claim&gt;
    /// filter without a per-request tucClient lookup. Null when the user
    /// has no NP scope.
    /// </summary>
    int? GetNpAgentId();

    /// <summary>
    /// True when the <c>NpAgentId</c> claim is missing entirely (pre-2026-06-03
    /// Hub sessions). Empty-string claim is <see cref="NpAgentIdClaimEmpty"/>.
    /// </summary>
    bool NpAgentIdClaimAbsent { get; }

    /// <summary>
    /// True when the <c>NpAgentId</c> claim is present but empty —
    /// Hub-authoritative "no NP linkage". Filters must deny without a DB
    /// fallback in this case.
    /// </summary>
    bool NpAgentIdClaimEmpty { get; }

    /// <summary>
    /// tucClient.UcclId for the logged-in user, stamped as the <c>ClientID</c>
    /// PascalCase claim by Hub. Used by the Customer/Internal data-scope
    /// predicate (WHERE UcjbClientId = &lt;claim&gt;) and as the lookup key
    /// for the transitional DB fallback when newer claims are absent.
    /// </summary>
    int? GetClientId();

    /// <summary>
    /// Branches the logged-in staff member is limited to, from the Hub <c>BranchIds</c> claim (comma list).
    /// Null when the claim is absent or empty: no restriction (every existing user and every super user).
    /// A non-empty claim holding no valid id gives an EMPTY list, which limits the user to no branch (fail closed).
    /// </summary>
    IReadOnlyList<int>? GetBranchIds();

    Task<Suggestion?> GetStaffInfoAsync();
    string GetTenantTimeZone();
    DateTimeOffset ConvertUtcToTenantTimeZone(DateTime utcDateTime);

    /// <summary>
    /// Supplies a tenant timezone for this request when the <c>TimeZone</c> claim
    /// is missing or empty. The claim still takes precedence when present; this is
    /// purely a fallback. Callers that have a reliable timezone the server-side
    /// claim may lack (e.g. the client's <c>window.TimeZone</c>, passed on the
    /// request) use this so timezone-converting features never silently degrade to
    /// UTC. A null/whitespace value is ignored.
    /// </summary>
    void SetTenantTimeZoneOverride(string? timeZone);
}
