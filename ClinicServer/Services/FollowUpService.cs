namespace ClinicServer.Services;

public sealed class FollowUpService
{
    public bool HasDuplicateOrder(IEnumerable<string> existingOrderCodes, string newOrderCode)
        => existingOrderCodes.Any(code => string.Equals(code, newOrderCode, StringComparison.OrdinalIgnoreCase));
}
