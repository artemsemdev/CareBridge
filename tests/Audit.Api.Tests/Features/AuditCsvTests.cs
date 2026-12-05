using Audit.Api.Features.ExportAuditRecords;

namespace Audit.Api.Tests.Features;

/// <summary>
/// The CSV export's cell escaping (threat model #93; ASVS 5.0 1.2.10, an L3 requirement met anyway): a cell that a
/// spreadsheet would run as a formula is turned into text, and RFC 4180 quoting keeps a cell from splitting the row.
/// </summary>
public sealed class AuditCsvTests
{
    [Theory]
    [InlineData("=HYPERLINK(\"https://example.com\")", "\"'=HYPERLINK(\"\"https://example.com\"\")\"")]
    [InlineData("+1+1", "'+1+1")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("@SUM(A1:A2)", "'@SUM(A1:A2)")]
    [InlineData("\t=1", "'\t=1")]
    [InlineData("\r=1", "\"'\r=1\"")]
    public void Escape_AFormula_BecomesText(string cell, string expected) => AuditCsv.Escape(cell).ShouldBe(expected);

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("", "")]
    public void Escape_QuotesOnlyWhatWouldSplitTheRow(string cell, string expected) => AuditCsv.Escape(cell).ShouldBe(expected);

    [Fact]
    public void Row_EscapesEveryCell_AndEndsWithCrLf() =>
        AuditCsv.Row(["=1", "a,b", "ok"]).ShouldBe("'=1,\"a,b\",ok\r\n");
}
