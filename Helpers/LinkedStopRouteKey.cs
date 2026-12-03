using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DespatchWeb.Models.Dto;

namespace DespatchWeb.Helpers;

/// <summary>
/// Identifies the previous, stop and next points a linked stop's default miles were measured between,
/// so a stored default can be recognised as stale once any of them moves.
/// </summary>
public static class LinkedStopRouteKey
{
    private const string Version = "v1";

    public static string Compute(JobCoordinates previous, JobCoordinates stop, JobCoordinates next)
    {
        var text = string.Create(CultureInfo.InvariantCulture,
            $"{Version}|{Point(previous)}|{Point(stop)}|{Point(next)}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];
    }

    private static string Point(JobCoordinates c) =>
        string.Create(CultureInfo.InvariantCulture, $"{c.Latitude ?? 0:F5}|{c.Longitude ?? 0:F5}");
}
