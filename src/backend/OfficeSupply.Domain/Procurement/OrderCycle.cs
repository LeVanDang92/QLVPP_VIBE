using System.Globalization;

namespace OfficeSupply.Domain.Procurement;

public sealed class OrderCycle
{
    private OrderCycle() { }

    public OrderCycle(string code, DateTimeOffset deadlineAt, DateTimeOffset now, Guid actor)
    {
        Id = Guid.CreateVersion7();
        Code = ValidateCode(code);
        DeadlineAt = deadlineAt.ToUniversalTime();
        CreatedAt = now.ToUniversalTime();
        CreatedBy = actor;
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = "";
    public DateTimeOffset DeadlineAt { get; private set; }
    public OrderCycleStatus Status { get; private set; }
    public string? ReopenedReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    public static bool IsValidCode(string? code) => code is { Length: 7 } &&
        DateOnly.TryParseExact(code + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    public bool IsSubmissionWindowOpen(DateTimeOffset now) => Status == OrderCycleStatus.Open && now < DeadlineAt;

    public void UpdateDraft(string code, DateTimeOffset deadlineAt, DateTimeOffset now, Guid actor)
    {
        RequireStatus(OrderCycleStatus.Draft);
        Code = ValidateCode(code);
        DeadlineAt = deadlineAt.ToUniversalTime();
        Touch(now, actor);
    }

    public void Open(DateTimeOffset now, Guid actor)
    {
        RequireStatus(OrderCycleStatus.Draft);
        RequireFutureDeadline(DeadlineAt, now);
        Status = OrderCycleStatus.Open;
        Touch(now, actor);
    }

    public void Close(DateTimeOffset now, Guid actor)
    {
        RequireStatus(OrderCycleStatus.Open);
        Status = OrderCycleStatus.Closed;
        Touch(now, actor);
    }

    public void Reopen(DateTimeOffset deadlineAt, string reason, DateTimeOffset now, Guid actor)
    {
        RequireStatus(OrderCycleStatus.Closed);
        RequireFutureDeadline(deadlineAt, now);
        ReopenedReason = ValidateReason(reason);
        DeadlineAt = deadlineAt.ToUniversalTime();
        Status = OrderCycleStatus.Open;
        Touch(now, actor);
    }

    public void ExtendDeadline(DateTimeOffset deadlineAt, string reason, DateTimeOffset now, Guid actor)
    {
        RequireStatus(OrderCycleStatus.Open);
        RequireFutureDeadline(deadlineAt, now);
        if (deadlineAt <= DeadlineAt)
        {
            throw new ArgumentException("An extension must be later than the current deadline.", nameof(deadlineAt));
        }

        ValidateReason(reason);
        DeadlineAt = deadlineAt.ToUniversalTime();
        Touch(now, actor);
    }

    private static void RequireFutureDeadline(DateTimeOffset deadlineAt, DateTimeOffset now)
    {
        if (deadlineAt <= now)
        {
            throw new ArgumentOutOfRangeException(nameof(deadlineAt), "The deadline must be in the future.");
        }
    }

    private static string ValidateReason(string reason)
    {
        var trimmed = reason.Trim();
        return trimmed.Length is > 0 and <= 1000 ? trimmed :
            throw new ArgumentException("A reason between 1 and 1000 characters is required.", nameof(reason));
    }

    private void RequireStatus(OrderCycleStatus expected)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException("The cycle is not in the required state.");
        }
    }

    private static string ValidateCode(string code) => IsValidCode(code) ? code :
        throw new ArgumentException("The cycle code must be a valid YYYY-MM value.", nameof(code));

    private void Touch(DateTimeOffset now, Guid actor)
    {
        UpdatedAt = now.ToUniversalTime();
        UpdatedBy = actor;
    }
}
