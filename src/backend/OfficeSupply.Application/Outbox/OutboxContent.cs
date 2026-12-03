using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OfficeSupply.Application.Outbox;

public static partial class OutboxContent
{
    public const int MaximumTypeLength = 100;
    public const int MaximumEventKeyLength = 200;
    public const int MaximumPayloadBytes = 16 * 1024;

    public static (string EventKey, string Payload) Create<TData>(OutboxEvent message, TData data) where TData : class
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(data);
        if (message.Type is not { Length: > 0 and <= MaximumTypeLength } || !EventTypePattern().IsMatch(message.Type))
        {
            throw new ArgumentException("Event type must use canonical lowercase ASCII dot-separated segments.", nameof(message));
        }

        if (message.ResourceId == Guid.Empty || message.OccurrenceId == Guid.Empty || message.RecipientUserId == Guid.Empty ||
            message.ActorId == Guid.Empty || message.SchemaVersion <= 0 || message.OccurredAt == default)
        {
            throw new ArgumentException("The event requires valid identifiers, a positive schema version and an occurrence time.",
                nameof(message));
        }

        var eventData = JsonSerializer.SerializeToElement(data, JsonSerializerOptions.Web);
        if (eventData.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Event data must be a structured JSON object.", nameof(data));
        }

        var envelope = new OutboxPayload<JsonElement>(message.SchemaVersion, message.ResourceId, message.OccurrenceId,
            message.RecipientUserId, message.OccurredAt.ToUniversalTime(), eventData);
        var payload = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonSerializerOptions.Web);
        if (payload.Length > MaximumPayloadBytes)
        {
            throw new ArgumentException("The serialized outbox payload exceeds 16 KiB.", nameof(data));
        }

        return ($"{message.Type}:{message.OccurrenceId:N}:{message.RecipientUserId:N}", Encoding.UTF8.GetString(payload));
    }

    [GeneratedRegex(@"\A[a-z][a-z0-9]*(?:-[a-z0-9]+)*(?:\.[a-z][a-z0-9]*(?:-[a-z0-9]+)*)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex EventTypePattern();
}
