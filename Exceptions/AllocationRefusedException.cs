namespace DespatchWeb.Exceptions;

/// <summary>A courier may not take these jobs (see <c>Helpers.AllocationRules</c>). Maps to 409.</summary>
public sealed class AllocationRefusedException(string message) : Exception(message);
