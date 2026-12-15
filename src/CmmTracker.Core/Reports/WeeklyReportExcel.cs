using ClosedXML.Excel;

namespace CmmTracker.Core.Reports;

/// <summary>Writes the weekly report as an Excel sheet in the same layout as the hand-made tracker.</summary>
public static class WeeklyReportExcel
{
    private const string Tick = "✓";
    private const string Cross = "✗";
    private static readonly XLColor TitleFill = XLColor.FromHtml("#C55A11");
    private static readonly XLColor Green = XLColor.FromHtml("#92D050");
    private static readonly XLColor Pink = XLColor.FromHtml("#FFC7CE");
    private static readonly XLColor Red = XLColor.FromHtml("#C00000");
    private static readonly XLColor Blue = XLColor.FromHtml("#00B0F0");
    private static readonly XLColor Grey = XLColor.FromHtml("#F2F2F2");
    private static readonly XLColor Amber = XLColor.FromHtml("#FFF2CC");

    public static void Save(WeeklyReport report, string path)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add($"Week {report.WeekNumber}");
        ws.Style.Font.FontName = "Calibri";
        ws.Style.Font.FontSize = 11;
        ws.Column(1).Width = 26;
        for (var c = 2; c <= 9; c++) ws.Column(c).Width = 13;

        var row = 1;
        var title = ws.Range(row, 1, row, 8);
        title.Merge().Value = "CMM SC Sample Tracker";
        title.Style.Fill.BackgroundColor = TitleFill;
        title.Style.Font.SetBold().Font.SetFontSize(20).Font.SetFontColor(XLColor.White);
        title.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Row(row).Height = 30;
        row++;

        ws.Cell(row, 1).Value = "Note:";
        ws.Range(row, 2, row, 5).Merge();
        ws.Cell(row, 6).Value = "W.C";
        ws.Range(row, 7, row, 8).Merge().Value = report.WeekStart.ToString("dd/MM/yyyy");
        ws.Range(row, 6, row, 8).Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
        ws.Range(row, 6, row, 8).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        row++;
        Legend(ws, row++, Tick, Green, XLColor.Black, "Sample measured");
        Legend(ws, row++, Cross, Pink, Red, "Sample not measured");
        Legend(ws, row++, "NA", Blue, XLColor.Black, "Machine/line not running etc");
        Legend(ws, row++, "…", Amber, XLColor.Black, "Due today, not measured yet");
        row++;

        foreach (var section in report.Sections)
        {
            row = Section(ws, row, $"{section.Title}  ({section.Measured} of {section.Due} measured)", report, section.Rows, awaitingRow: true);
            row++;
        }

        if (report.Masterpart.Count > 0)
        {
            row = Section(ws, row, $"Masterpart: {report.MasterpartProgram}", report, report.Masterpart, awaitingRow: false);
            row++;
        }

        // Other programs with part counts.
        row = Header(ws, row, "Other programs run (parts measured)", report, withTotal: true);
        if (report.OtherPrograms.Count == 0)
        {
            ws.Range(row, 1, row, 9).Merge().Value = "No other programs run this week.";
            ws.Range(row, 1, row, 9).Style.Font.Italic = true;
            row++;
        }
        foreach (var p in report.OtherPrograms)
        {
            ws.Cell(row, 1).Value = p.Label;
            ws.Cell(row, 1).Style.Font.Bold = true;
            for (var i = 0; i < p.Counts.Count; i++)
                if (p.Counts[i] > 0) ws.Cell(row, i + 2).Value = p.Counts[i];
            ws.Cell(row, 9).Value = p.Total;
            ws.Cell(row, 9).Style.Font.Bold = true;
            row++;
        }
        if (report.OtherPrograms.Count > 0)
        {
            ws.Cell(row, 1).Value = "Total";
            ws.Cell(row, 1).Style.Font.Bold = true;
            for (var i = 0; i < 7; i++) ws.Cell(row, i + 2).Value = report.OtherPrograms.Sum(p => p.Counts[i]);
            ws.Cell(row, 9).Value = report.OtherPrograms.Sum(p => p.Total);
            ws.Range(row, 1, row, 9).Style.Font.Bold = true;
            ws.Range(row, 1, row, 9).Style.Fill.BackgroundColor = Grey;
            row++;
        }
        Box(ws, row - 1, 9);
        row++;

        if (report.Utilisation.Count > 0)
        {
            row = Section(ws, row, "CMM utilisation (estimated)", report, report.Utilisation, awaitingRow: false);
            row++;
        }

        if (report.DayNotes.Count > 0)
        {
            ws.Cell(row, 1).Value = "Day notes";
            ws.Cell(row, 1).Style.Font.Bold = true;
            row++;
            foreach (var (day, notes) in report.DayNotes)
            {
                ws.Cell(row, 1).Value = day.ToString("ddd dd/MM");
                ws.Row(row).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
                var r = ws.Range(row, 2, row, 9).Merge();
                r.Value = notes;
                r.Style.Alignment.WrapText = true;
                ws.Row(row).Height = Math.Max(15, 15 * Math.Ceiling(notes.Length / 95.0));
                row++;
            }
            row++;
        }

        ws.Cell(row, 1).Value = $"Generated {report.GeneratedAt:dd/MM/yyyy HH:mm} by CMM Sample Tracker";
        ws.Cell(row, 1).Style.Font.Italic = true;
        ws.Cell(row, 1).Style.Font.FontColor = XLColor.Gray;

        ws.PageSetup.PageOrientation = XLPageOrientation.Portrait;
        ws.PageSetup.FitToPages(1, 0);
        ws.PageSetup.Margins.Left = ws.PageSetup.Margins.Right = 0.4;
        wb.SaveAs(path);
    }

    private static void Legend(IXLWorksheet ws, int row, string mark, XLColor fill, XLColor font, string text)
    {
        var c = ws.Cell(row, 1);
        c.Value = mark;
        c.Style.Fill.BackgroundColor = fill;
        c.Style.Font.FontColor = font;
        c.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        c.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        ws.Range(row, 2, row, 4).Merge().Value = text;
    }

    /// <summary>Section title, date row and day-name row. Returns the first data row.</summary>
    private static int Header(IXLWorksheet ws, int row, string title, WeeklyReport report, bool withTotal)
    {
        var lastCol = withTotal ? 9 : 8;
        var t = ws.Range(row, 1, row, lastCol).Merge();
        t.Value = title;
        t.Style.Font.Bold = true;
        t.Style.Font.FontSize = 12;
        t.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        t.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
        _sectionTop = row;
        row++;
        for (var i = 0; i < 7; i++)
        {
            var date = ws.Cell(row, i + 2);
            date.Value = report.Days[i].ToString("dd/MM/yyyy");
            date.Style.Font.FontSize = 9;
            date.Style.Font.Bold = true;
            var name = ws.Cell(row + 1, i + 2);
            name.Value = report.Days[i].DayOfWeek.ToString()[..3];
            name.Style.Font.Bold = true;
            name.Style.Font.FontSize = 12;
        }
        if (withTotal) ws.Cell(row + 1, 9).Value = "Total";
        var head = ws.Range(row, 1, row + 1, lastCol);
        head.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        head.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        head.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        ws.Range(row + 1, 1, row + 1, lastCol).Style.Font.Bold = true;
        return row + 2;
    }

    private static int _sectionTop;

    private static int Section(IXLWorksheet ws, int row, string title, WeeklyReport report, IReadOnlyList<ReportRow> rows, bool awaitingRow)
    {
        row = Header(ws, row, title, report, withTotal: false);
        foreach (var r in rows)
        {
            var label = ws.Cell(row, 1);
            label.Value = r.Label;
            label.Style.Font.Bold = true;
            label.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            for (var i = 0; i < r.Cells.Count && i < 7; i++)
            {
                var cell = ws.Cell(row, i + 2);
                var data = r.Cells[i];
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                switch (data.Mark)
                {
                    case CellMark.Measured:
                        cell.Value = data.Text.Length > 0 ? $"{Tick} {data.Text}" : Tick;
                        cell.Style.Fill.BackgroundColor = Green;
                        break;
                    case CellMark.NotMeasured:
                        cell.Value = Cross;
                        cell.Style.Fill.BackgroundColor = Pink;
                        cell.Style.Font.FontColor = Red;
                        break;
                    case CellMark.Pending:
                        cell.Value = "…";
                        cell.Style.Fill.BackgroundColor = Amber;
                        break;
                    default:
                        if (data.Text.Length > 0) cell.Value = data.Text;
                        break;
                }
            }
            row++;
        }
        if (awaitingRow)
        {
            var c = ws.Cell(row, 1);
            c.Value = "Parts awaiting Measurement";
            c.Style.Font.FontSize = 8;
            c.Style.Font.Bold = true;
            c.Style.Alignment.WrapText = true;
            ws.Row(row).Height = 28;
            row++;
        }
        Box(ws, row - 1, 8);
        return row;
    }

    private static void Box(IXLWorksheet ws, int lastRow, int lastCol)
    {
        var body = ws.Range(_sectionTop + 1, 1, lastRow, lastCol);
        body.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        body.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
        ws.Range(_sectionTop, 1, lastRow, lastCol).Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
    }
}
