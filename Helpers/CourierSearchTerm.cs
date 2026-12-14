namespace DespatchWeb.Helpers;

public static class CourierSearchTerm
{
    public const char LikeEscape = '\\';

    /// <summary>A courier code is often typed as "#3"; the "#" is never part of the code.</summary>
    public static string Normalise(string term) => (term ?? "").Trim().TrimStart('#', ' ', '\t').Trim();

    /// <summary>Makes the term literal inside a LIKE pattern that uses <see cref="LikeEscape"/> as its escape.</summary>
    public static string EscapeForLike(string term) => term
        .Replace("\\", "\\\\")
        .Replace("%", "\\%")
        .Replace("_", "\\_")
        .Replace("[", "\\[");
}
