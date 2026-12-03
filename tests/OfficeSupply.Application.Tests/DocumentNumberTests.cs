using System.Globalization;
using OfficeSupply.Application.DocumentNumbering;

namespace OfficeSupply.Application.Tests;

public sealed class DocumentNumberTests
{
    [Theory]
    [InlineData(1, "000001")]
    [InlineData(8, "000008")]
    [InlineData(123456, "123456")]
    [InlineData(1000000, "1000000")]
    [InlineData(long.MaxValue, "9223372036854775807")]
    public void Format_SupportedSequence_UsesAtLeastSixInvariantDigits(long sequence, string expected)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            Assert.Equal("REQ-202611-" + expected, DocumentNumber.Format(DocumentType.Requisition,
                DocumentNumber.PeriodFromOrderCycleCode("2026-11"), sequence));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Theory]
    [InlineData("2026-11", "202611")]
    [InlineData("2026-12", "202612")]
    [InlineData("2027-01", "202701")]
    public void PeriodFromOrderCycleCode_ValidMonth_UsesCyclePeriod(string cycleCode, string expected) =>
        Assert.Equal(expected, DocumentNumber.PeriodKey(DocumentNumber.PeriodFromOrderCycleCode(cycleCode)));

    [Theory]
    [InlineData("2026-00")]
    [InlineData("2026-13")]
    [InlineData("0000-11")]
    [InlineData("2026-1")]
    [InlineData(" 2026-11")]
    public void PeriodFromOrderCycleCode_InvalidInput_Throws(string cycleCode) =>
        Assert.Throws<ArgumentException>(() => DocumentNumber.PeriodFromOrderCycleCode(cycleCode));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Format_NonpositiveSequence_Throws(long sequence) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentNumber.Format(DocumentType.Requisition,
            new DateOnly(2026, 11, 1), sequence));

    [Fact]
    public void Prefix_UnsupportedDocumentType_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DocumentNumber.Prefix((DocumentType)0));
}
