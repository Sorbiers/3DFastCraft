using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using FastCraft3D.Geometry.Drawings;

namespace FastCraft3D.View;

/// <summary>
/// The title block of a drawing by the Russian ESKD: form 1 of GOST 2.104, the column for the archive
/// along the binding side, and the designation upside down in the top corner. The sizes are those of
/// the standard's own drawing of it.
///
/// Its words are Russian whatever the app is in, for the form is the standard's and not the app's.
/// </summary>
internal static class EskdForm
{
    private const double Label = 2.5;

    public static void Draw(DrawingContext dc, SheetLayout sheet, DrawingOptions options, Func<Vector2, Point> P, Pen main, Pen thin, DrawingRenderer.Lettering letters)
    {
        var at = sheet.TitleCorner;
        string Of(SheetField field) => options.TextOf(field);

        void Line(Pen pen, float x0, float y0, float x1, float y1) => dc.DrawLine(pen, P(at + new Vector2(x0, y0)), P(at + new Vector2(x1, y1)));
        void Say(string text, float x, float y, float width, float height, double size, bool left = false) =>
            Fit(dc, text, P(at + new Vector2(x, y + height)), width, height, size, letters, left);

        Line(main, 0, 55, 185, 55);
        Line(main, 0, 0, 0, 55);

        // The changes above and who signed below, eleven rows of five.
        float[] columns = [0, 7, 17, 40, 55, 65];
        for (int i = 1; i < columns.Length; i++) Line(main, columns[i], columns[i] is 7 ? 30 : 0, columns[i], 55);
        for (int row = 1; row <= 10; row++) Line(row is 6 or 7 ? main : thin, 0, row * 5, 65, row * 5);
        string[] heads = ["Изм.", "Лист", "№ докум.", "Подп.", "Дата"];
        for (int i = 0; i < heads.Length; i++) Say(heads[i], columns[i], 30, columns[i + 1] - columns[i], 5, Label);
        string[] signed = ["Разраб.", "Пров.", "Т. контр.", "", "Н. контр.", "Утв."];
        for (int i = 0; i < signed.Length; i++) Say(signed[i], 0.5f, 25 - i * 5, 16, 5, Label, left: true);
        SheetField?[] who = [SheetField.DrawnBy, SheetField.CheckedBy, SheetField.ProductionCheck, null, SheetField.StandardsCheck, SheetField.ApprovedBy];
        for (int i = 0; i < who.Length; i++)
            if (who[i] is { } field) Say(Of(field), 17.5f, 25 - i * 5, 22, 5, Label, left: true);
        Say(Of(SheetField.Date), 55, 25, 10, 5, Label);

        // The designation over the name, and the material under it.
        Line(main, 65, 40, 185, 40);
        Line(main, 65, 15, 185, 15);
        Line(main, 135, 0, 135, 40);
        Say(Of(SheetField.Designation), 65, 40, 120, 15, 7);
        Say(options.Title, 65, 15, 70, 25, 7);
        Say(Of(SheetField.Material), 65, 0, 70, 15, 5);

        // The letter, the mass and the scale, and which sheet of how many.
        Line(main, 135, 35, 185, 35);
        Line(main, 135, 20, 185, 20);
        Line(main, 150, 20, 150, 40);
        Line(main, 167, 20, 167, 40);
        Line(thin, 140, 20, 140, 35);
        Line(thin, 145, 20, 145, 35);
        Line(main, 155, 15, 155, 20);
        Say("Лит.", 135, 35, 15, 5, Label);
        Say("Масса", 150, 35, 17, 5, Label);
        Say("Масштаб", 167, 35, 18, 5, Label);
        Say(sheet.ScaleText, 167, 20, 18, 15, 5);
        // A page alone has no number, by the standard, and says that it is one.
        Say($"Лист {Of(SheetField.Sheet)}".Trim(), 135.5f, 15, 19, 5, Label, left: true);
        Say($"Листов {(Of(SheetField.Sheets) is { Length: > 0 } sheets ? sheets : "1")}", 155.5f, 15, 29, 5, Label, left: true);
        Say(Of(SheetField.Letter), 135, 20, 5, 15, 3.5);
        Say(Of(SheetField.Mass), 150, 20, 17, 15, 3.5);
        Say(Of(SheetField.Organization), 135, 0, 50, 15, 5);

        // The technical requirements, over the block and as wide.
        var notes = options.NoteLines;
        for (int i = 0; i < notes.Count; i++)
            Say(notes[i], 0, 55 + 2 + (notes.Count - 1 - i) * DrawingSheet.EskdNoteLine, 185, DrawingSheet.EskdNoteLine, 3.5, left: true);

        // Under the frame.
        Say("Копировал", 70, -5, 50, 5, Label);
        Say("Формат " + Format(sheet.Paper), 135, -5, 50, 5, Label);

        // The designation again, to be read with the sheet the other way up in a drawer: top left, or on
        // its side at the right for a page that lies.
        var corner = new Vector2(sheet.FrameMin.X, sheet.FrameMax.Y);
        dc.DrawRectangle(null, main, new Rect(P(corner), P(corner + new Vector2(DrawingSheet.EskdCornerWidth, -DrawingSheet.EskdCornerHeight))));
        if (Of(SheetField.Designation) is { Length: > 0 } designation)
        {
            var middle = P(corner + new Vector2(DrawingSheet.EskdCornerWidth / 2, -DrawingSheet.EskdCornerHeight / 2));
            dc.PushTransform(new RotateTransform(180, middle.X, middle.Y));
            Fit(dc, designation, P(corner), DrawingSheet.EskdCornerWidth, DrawingSheet.EskdCornerHeight, 7, letters, left: false);
            dc.Pop();
        }

        Archive(dc, sheet, P, main, letters);
    }

    /// <summary>The boxes down the binding side: their names in the 5 mm by the edge, room to write in the 7 by the frame.</summary>
    private static void Archive(DrawingContext dc, SheetLayout sheet, Func<Vector2, Point> P, Pen main, DrawingRenderer.Lettering letters)
    {
        (string Name, float Tall)[] boxes = [("Инв. № подл.", 25), ("Подп. и дата", 35), ("Взам. инв. №", 25), ("Инв. № дубл.", 25), ("Подп. и дата", 35)];
        float right = sheet.FrameMin.X, y = sheet.FrameMin.Y, total = boxes.Sum(b => b.Tall);
        foreach (float x in new[] { right - 12, right - 7 }) dc.DrawLine(main, P(new(x, y)), P(new(x, y + total)));
        dc.DrawLine(main, P(new(right - 12, y)), P(new(right, y)));
        foreach (var (name, tall) in boxes)
        {
            var middle = P(new(right - 9.5f, y + tall / 2));
            dc.PushTransform(new RotateTransform(-90, middle.X, middle.Y));
            Fit(dc, name, new Point(middle.X - tall / 2 * DrawingRenderer.PerMillimetre, middle.Y - 2.5 * DrawingRenderer.PerMillimetre), tall, 5, Label, letters, left: false);
            dc.Pop();
            y += tall;
            dc.DrawLine(main, P(new(right - 12, y)), P(new(right, y)));
        }
    }

    /// <summary>In the middle of its box, or from its left side, and smaller when it is too long for it.</summary>
    private static void Fit(DrawingContext dc, string text, Point corner, float width, float height, double size, DrawingRenderer.Lettering letters, bool left)
    {
        if (text.Length == 0) return;
        double wide = (width - Math.Max(1, size * 0.6)) * DrawingRenderer.PerMillimetre, high = height * DrawingRenderer.PerMillimetre;
        var written = DrawingRenderer.Formatted(text, size, DrawingRenderer.Ink, letters);
        if (written.Width > wide) written = DrawingRenderer.Formatted(text, size * wide / written.Width, DrawingRenderer.Ink, letters);
        double x = left ? 0.5 * DrawingRenderer.PerMillimetre : (width * DrawingRenderer.PerMillimetre - written.Width) / 2;
        dc.DrawText(written, new Point(corner.X + x, corner.Y + (high - written.Height) / 2));
    }

    private static string Format(Vector2 paper)
    {
        float tall = MathF.Max(paper.X, paper.Y);
        return MathF.Abs(tall - 297f) < 3f ? "А4" : MathF.Abs(tall - 420f) < 3f ? "А3"
            : $"{MathF.Min(paper.X, paper.Y).ToString("0", CultureInfo.InvariantCulture)}х{tall.ToString("0", CultureInfo.InvariantCulture)}";
    }
}
