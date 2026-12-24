namespace DespatchWeb.Exceptions;

/// <summary>See <c>Helpers.InternationalHoldRules</c>. The message is safe to show to the user.</summary>
public sealed class InternationalPriceRequiredException()
    : Exception("Add a price to this international booking before releasing it.");
