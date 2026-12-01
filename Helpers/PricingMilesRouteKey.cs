using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DespatchWeb.Helpers;

/// <summary>
/// Identifies the pickup and delivery points a job's stored pricing miles were measured between,
/// so a re-rate can tell whether the points have moved since without knowing who changed them.
/// </summary>
public static class PricingMilesRouteKey
{
    private const string Version = "v1";

    public static string Compute(decimal fromLat, decimal fromLong, decimal toLat, decimal toLong)
    {
        var text = string.Create(CultureInfo.InvariantCulture,
            $"{Version}|{fromLat:F5}|{fromLong:F5}|{toLat:F5}|{toLong:F5}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];
    }
}
