using Xunit;
using aberaTech.Fitness.Workbook;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// A goal changed on the page is written into the workbook. The sheet keeps
/// its own way of writing a time, and a goal the sheet works out is refused.
/// </summary>
public sealed class GoalWorkbookWriteTests
{
    private static GoalSheet Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return GoalWorkbook.Parse(stream);
    }

    private static WorkbookRow Row(byte[] bytes, int row) => Read(bytes).Rows.Single(r => r.Row == row);

    /// <summary>The fixture with one cell given a formula and its cached value.</summary>
    private static byte[] WithFormula(byte[] bytes, string reference, string formula)
    {
        using var buffer = new MemoryStream();
        buffer.Write(bytes);
        using (var document = SpreadsheetDocument.Open(buffer, isEditable: true))
        {
            var cell = document.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<Cell>()
                .Single(c => c.CellReference?.Value == reference);
            cell.CellFormula = new CellFormula(formula);
            document.WorkbookPart.Workbook!.Save();
        }

        return buffer.ToArray();
    }

    private static Cell CellAt(byte[] bytes, string reference)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var document = SpreadsheetDocument.Open(stream, isEditable: false);
        return (Cell)document.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<Cell>()
            .Single(c => c.CellReference?.Value == reference).CloneNode(true);
    }

    [Fact]
    public void A_number_goal_is_written_and_read_back()
    {
        var edited = GoalWorkbook.SetNumber(WorkbookFixture.Build(), 8, "F", 70);

        Assert.Equal(70, Row(edited, 8).Goal.Number);
        Assert.Equal(44, Row(edited, 8).Baseline.Number);
    }

    [Fact]
    public void A_time_written_as_TIME_stays_a_TIME_formula()
    {
        var bytes = WithFormula(WorkbookFixture.Build(), "F3", "TIME(0,34,0)");

        var edited = GoalWorkbook.SetNumber(bytes, 3, "F", WorkbookFixture.Time(0, 32, 30), time: true);

        Assert.Equal("TIME(0,32,30)", CellAt(edited, "F3").CellFormula?.Text);
        Assert.Equal(1950, GoalCatalog.Read(Row(edited, 3).Goal, GoalUnit.Seconds));
    }

    [Fact]
    public void A_tenth_of_a_second_is_written_as_the_number()
    {
        var bytes = WithFormula(WorkbookFixture.Build(), "F13", "TIME(0,0,41)");

        var edited = GoalWorkbook.SetNumber(bytes, 13, "F", WorkbookFixture.Time(0, 0, 40.5), time: true);

        Assert.Null(CellAt(edited, "F13").CellFormula);
        Assert.Equal(40.5, GoalCatalog.Read(Row(edited, 13).Goal, GoalUnit.Seconds));
    }

    [Fact]
    public void A_goal_the_sheet_works_out_is_refused()
    {
        var bytes = WithFormula(WorkbookFixture.Build(), "F18", "A18*$F$16");

        var refused = Assert.Throws<GoalWorkbookException>(() => GoalWorkbook.SetNumber(bytes, 18, "F", 250));

        Assert.Contains("=A18*$F$16", refused.Message, StringComparison.Ordinal);
        Assert.False(GoalWorkbook.CanSet(Row(bytes, 18).Goal));
    }

    [Fact]
    public void Only_a_plain_value_or_a_TIME_can_be_set()
    {
        Assert.True(GoalWorkbook.CanSet(new WorkbookCell(1, null)));
        Assert.True(GoalWorkbook.CanSet(new WorkbookCell(0.02, null, "TIME(0, 30, 0)")));
        Assert.False(GoalWorkbook.CanSet(new WorkbookCell(240, null, "C17*2")));
    }

    [Fact]
    public void A_goal_that_multiplies_the_one_set_shows_its_new_value()
    {
        var bytes = WithFormula(WorkbookFixture.Build(), "F18", "A18*$F$16");

        var edited = GoalWorkbook.SetNumber(bytes, 16, "F", 160);

        Assert.Equal(160, Row(edited, 16).Goal.Number);
        Assert.Equal(240, Row(edited, 18).Goal.Number);
    }

    [Fact]
    public void An_empty_goal_cell_is_added_in_column_order()
    {
        var edited = GoalWorkbook.SetNumber(WorkbookFixture.Build(), 20, "F", 120);

        Assert.Equal(120, Row(edited, 20).Goal.Number);
        Assert.Equal(100, Row(edited, 20).Ideal.Number);
    }

    [Fact]
    public void A_row_past_the_sheet_is_refused()
    {
        Assert.Throws<GoalWorkbookException>(() => GoalWorkbook.SetNumber(WorkbookFixture.Build(), 400, "F", 1));
    }
}
