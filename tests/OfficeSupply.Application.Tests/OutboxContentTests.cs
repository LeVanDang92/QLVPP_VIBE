using System.Globalization;
using System.Text;
using System.Text.Json;
using OfficeSupply.Application.Outbox;

namespace OfficeSupply.Application.Tests;

public sealed class OutboxContentTests
{
    private static readonly OutboxEvent Sample = new("test.recorded", 1,
        Guid.Parse("aabbccdd-1111-1111-1111-111111111111"), Guid.Parse("aabbccdd-2222-2222-2222-222222222222"),
        Guid.Parse("aabbccdd-3333-3333-3333-333333333333"), new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.FromHours(7)));

    [Fact]
    public void Create_ValidEvent_UsesCanonicalRecipientKeyAndRoundTripsInvariantJson()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("vi-VN");
            var data = new TestData("Đã xử lý yêu cầu", 12.5m);
            var (key, payload) = OutboxContent.Create(Sample, data);
            Assert.Equal("test.recorded:aabbccdd222222222222222222222222:aabbccdd333333333333333333333333", key);
            Assert.Contains("\"schemaVersion\":1", payload, StringComparison.Ordinal);
            Assert.Contains("\"amount\":12.5", payload, StringComparison.Ordinal);
            var restored = Assert.IsType<OutboxPayload<TestData>>(
                JsonSerializer.Deserialize<OutboxPayload<TestData>>(payload, JsonSerializerOptions.Web));
            Assert.Equal(Sample.SchemaVersion, restored.SchemaVersion);
            Assert.Equal(Sample.ResourceId, restored.ResourceId);
            Assert.Equal(Sample.OccurrenceId, restored.OccurrenceId);
            Assert.Equal(Sample.RecipientUserId, restored.RecipientUserId);
            Assert.Equal(Sample.OccurredAt, restored.OccurredAt);
            Assert.Equal(TimeSpan.Zero, restored.OccurredAt.Offset);
            Assert.Equal(data, restored.Data);
            using var json = JsonDocument.Parse(payload);
            Assert.Equal(new[] { "schemaVersion", "resourceId", "occurrenceId", "recipientUserId", "occurredAt", "data" },
                json.RootElement.EnumerateObject().Select(item => item.Name));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void Create_SameOccurrenceAndRecipient_KeyIsStableAcrossChangesInPayloadAndTime()
    {
        var data = new TestData("First", 1);
        var key = OutboxContent.Create(Sample, data).EventKey;
        Assert.Equal(key, OutboxContent.Create(Sample with { OccurredAt = Sample.OccurredAt.AddMinutes(1) },
            data with { Label = "Retry" }).EventKey);
        Assert.NotEqual(key, OutboxContent.Create(Sample with { OccurrenceId = Guid.NewGuid() }, data).EventKey);
        Assert.NotEqual(key, OutboxContent.Create(Sample with { RecipientUserId = Guid.NewGuid() }, data).EventKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("test")]
    [InlineData("Test.recorded")]
    [InlineData("test.recorded ")]
    [InlineData("test.đã")]
    [InlineData("test..recorded")]
    [InlineData("test:recorded")]
    public void Create_InvalidType_RejectsNoncanonicalKey(string type) =>
        Assert.Throws<ArgumentException>(() => OutboxContent.Create(Sample with { Type = type }, new TestData("x", 0)));

    [Fact]
    public void Create_TypeAtLengthLimit_FitsKeyColumn()
    {
        var type = "test." + new string('a', 95);
        var data = new TestData("x", 0);
        var key = OutboxContent.Create(Sample with { Type = type }, data).EventKey;
        Assert.Equal(166, key.Length);
        Assert.Throws<ArgumentException>(() => OutboxContent.Create(Sample with { Type = type + "b" }, data));
    }

    [Fact]
    public void Create_InvalidEnvelopeOrNonObjectData_RejectsInput()
    {
        var data = new TestData("x", 0);
        Assert.Throws<ArgumentException>(() => OutboxContent.Create(Sample with { ResourceId = Guid.Empty }, data));
        Assert.Throws<ArgumentException>(() => OutboxContent.Create(Sample with { OccurrenceId = Guid.Empty }, data));
        Assert.Throws<ArgumentException>(() => OutboxContent.Create(Sample with { RecipientUserId = Guid.Empty }, data));
        Assert.Throws<ArgumentException>(() => OutboxContent.Create(Sample with { ActorId = Guid.Empty }, data));
        Assert.Throws<ArgumentException>(() => OutboxContent.Create(Sample with { SchemaVersion = 0 }, data));
        Assert.Throws<ArgumentException>(() => OutboxContent.Create(Sample with { OccurredAt = default }, data));
        Assert.Throws<ArgumentException>(() => OutboxContent.Create(Sample, "plain string"));
    }

    [Fact]
    public void Create_PayloadSizeBound_ChecksSerializedUtf8Envelope()
    {
        var data = new TestData("", 0);
        var initialSize = Encoding.UTF8.GetByteCount(OutboxContent.Create(Sample, data).Payload);
        var label = new string('a', OutboxContent.MaximumPayloadBytes - initialSize);
        var payload = OutboxContent.Create(Sample, data with { Label = label }).Payload;
        Assert.Equal(OutboxContent.MaximumPayloadBytes, Encoding.UTF8.GetByteCount(payload));
        Assert.Throws<ArgumentException>(() => OutboxContent.Create(Sample, data with { Label = label + "a" }));
    }

    private sealed record TestData(string Label, decimal Amount);
}
