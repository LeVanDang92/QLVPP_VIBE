using OfficeSupply.Domain.Procurement;

namespace OfficeSupply.Application.Features.OrderCycles;

public sealed class OrderCycleHandler(IOrderCycleStore store)
{
    public Task<OrderCycleResult> ExecuteAsync(OrderCycleAction action, Guid actor, string correlationId,
        Guid? id, Guid? key, byte[]? version, string? code, string? deadline, string? reason, CancellationToken token)
    {
        DateTimeOffset? instant = null;
        if (action is OrderCycleAction.Create or OrderCycleAction.Update or OrderCycleAction.Reopen or OrderCycleAction.ExtendDeadline)
        {
            if (!OrderCycleDeadline.TryParseUtc(deadline, out var parsed))
            {
                return Invalid();
            }

            instant = parsed;
        }

        if (action is OrderCycleAction.Create or OrderCycleAction.Update && !OrderCycle.IsValidCode(code))
        {
            return Invalid();
        }

        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (reason is { Length: > 1000 } || (action is OrderCycleAction.Reopen or OrderCycleAction.ExtendDeadline && reason is null))
        {
            return Invalid();
        }

        return store.WriteAsync(new(action, actor, correlationId, id, key, version, code, instant, reason), token);
    }

    private static Task<OrderCycleResult> Invalid() => Task.FromResult(new OrderCycleResult(400, Code: "VALIDATION_FAILED"));
}
