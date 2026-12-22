using System.Globalization;
using System.Text;
using NoiseTrace.Reporting.Fonts;
using NoiseTrace.Reporting.Text;
using SkiaSharp;

namespace NoiseTrace.Reporting.Pdf;

/// <summary>One thing drawn on a page. <paramref name="Text"/> is its plain text, kept for tests.</summary>
internal readonly record struct PdfItem(SKRect Bounds, string? Text, Action<SKCanvas, SKPaint> Draw);

/// <summary>A composed page: content first, page furniture (header, footer) added once the page count is known.</summary>
internal sealed class PdfPage
{
    public List<PdfItem> Items { get; } = [];
}

/// <summary>
/// Renders a <see cref="ReportModel"/> as a paginated PDF. A small flow layout: blocks are placed top to bottom,
/// paragraphs and lists break between lines (never leaving a single line behind), tables break between rows and
/// repeat their header, headings stay with what follows them, charts and notes are never split.
/// <para>All lengths are PDF points. One instance composes one document on one thread.</para>
/// </summary>
internal sealed class PdfReportRenderer : IDisposable
{
    private const float MarginX = 46f;
    private const float TopMargin = 58f;
    private const float BottomMargin = 50f;

    private const float BodySize = 9.5f;
    private const float SmallSize = 8.5f;
    private const float TableSize = 8.75f;
    private const float HeadSize = 8f;
    private const float DetailSize = 7.8f;
    private const float LineFactor = 1.42f;
    private const float CellPadX = 7f;
    private const float CellPadY = 3.6f;
    private const float MeterWidth = 32f;
    private const float MeterGap = 6f;
    /// <summary>A chart may shrink to this fraction when that saves it from moving to the next page.</summary>
    private const float ChartShrink = 0.85f;

    private static readonly SKColor Ink = new(0x16, 0x1A, 0x1E);
    private static readonly SKColor Secondary = new(0x4A, 0x54, 0x5E);
    private static readonly SKColor Border = new(0xDC, 0xE0, 0xE4);
    private static readonly SKColor StrongBorder = new(0xBE, 0xC6, 0xCD);
    private static readonly SKColor Track = new(0xD2, 0xD7, 0xDC);
    private static readonly SKColor Accent = new(0x0B, 0x9C, 0x89);

    private readonly ReportModel _model;
    private readonly TextPainter _painter = new();
    private readonly List<PdfPage> _pages = [];
    private readonly float _pageWidth;
    private readonly float _pageHeight;
    private readonly float _width;
    private readonly float _bottom;
    private float _y;

    private PdfReportRenderer(ReportModel model)
    {
        _model = model;
        (_pageWidth, _pageHeight) = model.Paper == PaperSize.Letter ? (612f, 792f) : (595.28f, 841.89f);
        _width = _pageWidth - 2 * MarginX;
        _bottom = _pageHeight - BottomMargin;
    }

    public static void Render(ReportModel model, Stream output)
    {
        using var renderer = new PdfReportRenderer(model);
        renderer.Compose();

        var metadata = SKDocumentPdfMetadata.Default;
        var mark = model.OriginMark is null ? "" : model.OriginMark + " \u00B7 ";
        metadata.Title = mark + model.Title + " \u00B7 " + model.SessionName;
        metadata.Subject = model.OriginBanner?.Text ?? model.Title;
        metadata.Creator = model.VersionText;
        metadata.Producer = model.VersionText;
        metadata.Creation = model.GeneratedAt.UtcDateTime;
        metadata.Modified = model.GeneratedAt.UtcDateTime;

        using var document = SKDocument.CreatePdf(output, metadata)
            ?? throw new InvalidOperationException("The PDF document could not be created.");
        using var paint = new SKPaint { IsAntialias = true };
        var subsets = renderer.SubsetFonts(paint);
        try
        {
            foreach (var page in renderer._pages)
            {
                var canvas = document.BeginPage(renderer._pageWidth, renderer._pageHeight);
                foreach (var item in page.Items) item.Draw(canvas, paint);
                document.EndPage();
            }
            document.Close();
        }
        finally
        {
            foreach (var typeface in subsets) typeface.Dispose();
        }
    }

    /// <summary>Replaces the fonts of the document by copies that contain only the characters it uses.</summary>
    private List<SKTypeface> SubsetFonts(SKPaint paint)
    {
        var usage = new Dictionary<SKTypeface, HashSet<int>>();
        using (var nowhere = new SKNoDrawCanvas((int)_pageWidth, (int)_pageHeight))
        {
            _painter.Usage = usage;
            foreach (var item in _pages.SelectMany(p => p.Items))
                if (item.Text is not null) item.Draw(nowhere, paint);
            _painter.Usage = null;
        }
        var substitutes = new Dictionary<SKTypeface, SKTypeface>();
        foreach (var (typeface, codePoints) in usage)
            if (FontSubset.Create(typeface, codePoints) is { } subset) substitutes[typeface] = subset;
        _painter.Substitutes = substitutes;
        return [.. substitutes.Values];
    }

    /// <summary>Composes without writing a file: the plain text and the bounds of everything on each page.</summary>
    internal static (IReadOnlyList<PdfPage> Pages, SKSize PageSize) Layout(ReportModel model)
    {
        using var renderer = new PdfReportRenderer(model);
        renderer.Compose();
        return (renderer._pages, new SKSize(renderer._pageWidth, renderer._pageHeight));
    }

    public void Dispose() => _painter.Dispose();

    // ---- flow ----------------------------------------------------------------------------------------------

    private bool AtTop => _y <= TopMargin + 0.5f;

    private float PageCapacity => _bottom - TopMargin;

    private void Compose()
    {
        NewPage();
        DocumentHeader();
        if (_model.OriginBanner is { } banner)
        {
            _y += 12;
            Callout(banner, 14, 2);
        }

        foreach (var section in _model.Sections)
        {
            // The section title is laid out like a block, so it shares the keep-with-next logic.
            var blocks = new List<ReportBlock>(section.Blocks.Count + 1) { new SectionTitle(section.Title) };
            blocks.AddRange(section.Blocks);
            for (var i = 0; i < blocks.Count; i++)
            {
                var gap = GapBefore(blocks, i);
                if (!AtTop && _y + gap + MinimumHeight(blocks, i) > _bottom) NewPage();
                if (!AtTop) _y += gap;
                Place(blocks[i]);
            }
        }

        var footer = Paragraph(_model.Footer[0], SmallSize, Secondary);
        if (_y + 24 + footer.Height > _bottom) NewPage();
        else _y += 24;
        Flow(footer, MarginX);
        Furniture();
    }

    private sealed record SectionTitle(string Text) : ReportBlock;

    private void NewPage()
    {
        _pages.Add(new PdfPage());
        _y = TopMargin;
    }

    private static float GapBefore(List<ReportBlock> blocks, int index) => blocks[index] switch
    {
        SectionTitle => 24,
        _ when blocks[index - 1] is SectionTitle => 8,
        HeadingBlock => 20,
        _ when blocks[index - 1] is HeadingBlock => 2,
        ParagraphBlock { Label: not null } => 8,
        ParagraphBlock => 6,
        ListBlock { Label: not null } => 9,
        ChartBlock => 12,
        TableBlock => 10,
        _ => 8,
    };

    /// <summary>
    /// Space a block needs on the current page to be worth starting there. A title needs itself and the start of
    /// what follows; a chart or a note needs all of itself.
    /// </summary>
    private float MinimumHeight(List<ReportBlock> blocks, int index)
    {
        var block = blocks[index];
        var own = block switch
        {
            SectionTitle title => TitleLayout(title.Text).Height + 5,
            HeadingBlock heading => HeadingLayout(heading).Height,
            ParagraphBlock p => LabelHeight(p.Label) + MinimumLines(ParagraphLayout(p)),
            ListBlock list => LabelHeight(list.Label) + (list.Items.Count == 0 ? 0 : MinimumLines(ItemLayout(list.Items[0]))),
            LevelBlock => BodySize * LineFactor,
            CalloutBlock callout => CalloutHeight(callout, 10.5f),
            ChartBlock chart => ChartSize(chart).Height * ChartShrink + CaptionHeight(chart),
            KeyValueBlock or TableBlock => PrepareTable(block).MinimumHeight,
            _ => 0,
        };
        // Introductory lines stay with what they introduce, and a confidence with its chart.
        var keepWithNext = index + 1 < blocks.Count && block switch
        {
            SectionTitle or HeadingBlock => true,
            ParagraphBlock { Style: ParagraphStyle.Muted } when blocks[index - 1] is HeadingBlock => true,
            ParagraphBlock => blocks[index - 1] is SectionTitle && blocks[index + 1] is TableBlock or LevelBlock,
            LevelBlock => blocks[index + 1] is ChartBlock,
            _ => false,
        };
        if (keepWithNext)
            own += GapBefore(blocks, index + 1) + MinimumHeight(blocks, index + 1);
        return Math.Min(own, PageCapacity);
    }

    private static float MinimumLines(TextLayout layout) => Math.Min(layout.Lines.Count, layout.Lines.Count == 3 ? 3 : 2) * layout.LineHeight;

    private void Place(ReportBlock block)
    {
        switch (block)
        {
            case SectionTitle title:
                Flow(TitleLayout(title.Text), MarginX);
                _y += 5;
                Rule(MarginX, _y, _width, Border);
                break;
            case HeadingBlock heading:
                Heading(heading);
                break;
            case ParagraphBlock paragraph:
                Label(paragraph.Label);
                Flow(ParagraphLayout(paragraph), MarginX);
                break;
            case ListBlock list:
                Label(list.Label);
                foreach (var item in list.Items) ListItem(item);
                break;
            case LevelBlock level:
                Level(level);
                break;
            case CalloutBlock callout:
                Callout(callout, 10.5f, 1);
                break;
            case ChartBlock chart:
                Chart(chart);
                break;
            case KeyValueBlock or TableBlock:
                Table(PrepareTable(block));
                break;
            default:
                throw new NotSupportedException($"Unknown report block '{block.GetType().Name}'.");
        }
    }

    // ---- primitives ----------------------------------------------------------------------------------------

    private void Add(SKRect bounds, string? text, Action<SKCanvas, SKPaint> draw) => _pages[^1].Items.Add(new PdfItem(bounds, text, draw));

    private void Rule(float x, float y, float width, SKColor color, float thickness = 0.75f) =>
        Add(new SKRect(x, y, x + width, y + thickness), null, (canvas, paint) =>
        {
            paint.Style = SKPaintStyle.Fill;
            paint.Color = color;
            canvas.DrawRect(x, y, width, thickness, paint);
        });

    private void Box(SKRect rect, float radius, SKColor fill, SKColor? border = null, float borderWidth = 1) =>
        Add(rect, null, (canvas, paint) =>
        {
            paint.Style = SKPaintStyle.Fill;
            paint.Color = fill;
            canvas.DrawRoundRect(rect, radius, radius, paint);
            if (border is not { } color) return;
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = borderWidth;
            paint.Color = color;
            canvas.DrawRoundRect(rect, radius, radius, paint);
            paint.Style = SKPaintStyle.Fill;
        });

    private void Lines(TextLayout layout, float x, float y, float width, HAlign align = HAlign.Left, int first = 0, int count = int.MaxValue)
    {
        count = Math.Min(count, layout.Lines.Count - first);
        if (count <= 0) return;
        var text = new StringBuilder();
        for (var i = first; i < first + count; i++) text.Append(text.Length > 0 ? "\n" : "").Append(layout.LineText(i));
        Add(new SKRect(x, y, x + width, y + count * layout.LineHeight), text.ToString(), (canvas, paint) =>
        {
            paint.Style = SKPaintStyle.Fill;
            layout.Draw(canvas, _painter, paint, x, y, width, align, first, count);
        });
    }

    private TextLayout Paragraph(string text, float size, SKColor color, float? width = null, bool bold = false, float lineFactor = LineFactor) =>
        TextLayout.Create(text, new TextStyle(size, bold, color), width ?? _width, _painter, lineFactor);

    /// <summary>Places a paragraph, continuing on the next page without leaving a single line on either side.</summary>
    private void Flow(TextLayout layout, float x)
    {
        var first = 0;
        while (first < layout.Lines.Count)
        {
            var remaining = layout.Lines.Count - first;
            var fitting = (int)((_bottom - _y + 0.1f) / layout.LineHeight);
            if (fitting < remaining)
            {
                if (remaining - fitting == 1) fitting--;
                if (fitting < (first == 0 ? 2 : 1) && !AtTop)
                {
                    NewPage();
                    continue;
                }
                fitting = Math.Max(1, fitting);
            }
            var count = Math.Min(fitting, remaining);
            Lines(layout, x, _y, layout.Width + 1, HAlign.Left, first, count);
            _y += count * layout.LineHeight;
            first += count;
            if (first < layout.Lines.Count) NewPage();
        }
    }

    // ---- text blocks ---------------------------------------------------------------------------------------

    private TextLayout TitleLayout(string text) => Paragraph(text, 14, Ink, bold: true, lineFactor: 1.3f);

    private TextLayout ParagraphLayout(ParagraphBlock p) => p.Style switch
    {
        ParagraphStyle.Lead => Paragraph(p.Text, 12, Ink),
        ParagraphStyle.Muted => Paragraph(p.Text, SmallSize, Secondary),
        _ => Paragraph(p.Text, BodySize, Ink),
    };

    private TextLayout ItemLayout(string text) => Paragraph(text, BodySize, Ink, _width - 12);

    private float LabelHeight(string? label) => label is null ? 0 : Paragraph(label, BodySize, Ink, bold: true).Height + 1;

    private void Label(string? label)
    {
        if (label is null) return;
        Flow(Paragraph(label, BodySize, Ink, bold: true), MarginX);
        _y += 1;
    }

    private void ListItem(string text)
    {
        var layout = ItemLayout(text);
        if (layout.Lines.Count == 0) return;
        if (!AtTop && _y + MinimumLines(layout) > _bottom) NewPage();
        var centre = new SKPoint(MarginX + 3.5f, _y + layout.LineHeight / 2);
        Add(new SKRect(centre.X - 1.5f, centre.Y - 1.5f, centre.X + 1.5f, centre.Y + 1.5f), null, (canvas, paint) =>
        {
            paint.Style = SKPaintStyle.Fill;
            paint.Color = Secondary;
            canvas.DrawCircle(centre, 1.4f, paint);
        });
        Flow(layout, MarginX + 12);
        _y += 2;
    }

    private void Level(LevelBlock level)
    {
        var label = Paragraph(level.Label, BodySize, Ink, bold: true);
        Lines(label, MarginX, _y, label.Width + 1);
        var x = MarginX + label.Width + 8;
        Meter(level.Level, x, _y + label.LineHeight / 2);
        x += MeterWidth + MeterGap;
        var text = Paragraph(level.LevelText, BodySize, Ink, _pageWidth - MarginX - x);
        Lines(text, x, _y, text.Width + 1);
        _y += Math.Max(label.Height, text.Height);
    }

    /// <summary>The four-step bar of the design system; the word always stands next to it.</summary>
    private void Meter(int level, float x, float centreY) =>
        Add(new SKRect(x, centreY - 2.5f, x + MeterWidth, centreY + 2.5f), null, (canvas, paint) =>
        {
            paint.Style = SKPaintStyle.Fill;
            const float segment = (MeterWidth - 2 * 1.6f) / 3;
            for (var i = 0; i < 3; i++)
            {
                paint.Color = i < level ? Accent : Track;
                canvas.DrawRoundRect(x + i * (segment + 1.6f), centreY - 2.4f, segment, 4.8f, 1.1f, 1.1f, paint);
            }
        });

    private float BadgeWidth(string text, float size = 7.8f) => _painter.Measure(text, size, true) + 10;

    /// <summary>A badge, vertically centred on a line of text.</summary>
    private void Badge(string text, ReportTone tone, float x, float centreY, float size = 7.8f)
    {
        var (fill, ink) = Colors(tone);
        var layout = Paragraph(text, size, ink, 400, bold: true);
        var rect = new SKRect(x, centreY - size * 0.82f, x + BadgeWidth(text, size), centreY + size * 0.82f);
        Box(rect, 2.5f, fill);
        Lines(layout, rect.Left + 5, centreY - layout.LineHeight / 2, layout.Width + 1);
    }

    private TextLayout HeadingLayout(HeadingBlock heading) =>
        Paragraph(heading.Text, 11.5f, Ink, _width - (heading.Badge is null ? 0 : BadgeWidth(heading.Badge) + 8), bold: true, lineFactor: 1.32f);

    private void Heading(HeadingBlock heading)
    {
        var layout = HeadingLayout(heading);
        if (heading.Badge is not null && layout.Lines.Count > 0)
            Badge(heading.Badge, heading.BadgeTone, MarginX + (layout.Lines.Count == 1 ? layout.Width + 8 : _width - BadgeWidth(heading.Badge)), _y + layout.LineHeight / 2);
        Flow(layout, MarginX);
    }

    private static (SKColor Fill, SKColor Ink) Colors(ReportTone tone) => tone switch
    {
        ReportTone.Info or ReportTone.Notice => (new SKColor(0xDD, 0xEC, 0xF9), new SKColor(0x1A, 0x68, 0xAE)),
        ReportTone.Attention => (new SKColor(0xFA, 0xEB, 0xD9), new SKColor(0x8F, 0x50, 0x0B)),
        ReportTone.Critical => (new SKColor(0xFA, 0xDD, 0xE0), new SKColor(0xB0, 0x24, 0x36)),
        ReportTone.Simulated => (new SKColor(0xE7, 0xE3, 0xFB), new SKColor(0x4A, 0x37, 0xB8)),
        _ => (new SKColor(0xE7, 0xEA, 0xED), Secondary),
    };

    private float CalloutHeight(CalloutBlock callout, float titleSize) =>
        Paragraph(callout.Title, titleSize, Ink, _width - 24, bold: true).Height + Paragraph(callout.Text, BodySize, Ink, _width - 24).Height + 16;

    private void Callout(CalloutBlock callout, float titleSize, float borderWidth)
    {
        var (fill, ink) = Colors(callout.Tone);
        var title = Paragraph(callout.Title, titleSize, ink, _width - 24, bold: true);
        var text = Paragraph(callout.Text, BodySize, Ink, _width - 24);
        var height = title.Height + text.Height + 16;
        Box(new SKRect(MarginX + borderWidth / 2, _y, MarginX + _width - borderWidth / 2, _y + height), 4, fill, ink, borderWidth);
        Lines(title, MarginX + 12, _y + 8, _width - 24);
        Lines(text, MarginX + 12, _y + 8 + title.Height, _width - 24);
        _y += height;
    }

    // ---- charts --------------------------------------------------------------------------------------------

    private TextLayout CaptionLayout(ChartBlock chart) => Paragraph(chart.Caption, SmallSize, Secondary);

    private float CaptionHeight(ChartBlock chart) => 5 + CaptionLayout(chart).Height;

    private SKSize ChartSize(ChartBlock chart, float available = float.MaxValue)
    {
        var height = _width * chart.PixelHeight / chart.PixelWidth;
        var limit = Math.Min(available, PageCapacity - CaptionHeight(chart) - 40); // leaves room for a section title above it
        return height <= limit ? new SKSize(_width, height) : new SKSize(_width * limit / height, limit);
    }

    private void Chart(ChartBlock chart)
    {
        var size = ChartSize(chart, _bottom - _y - CaptionHeight(chart));
        var caption = CaptionLayout(chart);
        var rect = SKRect.Create(MarginX + (_width - size.Width) / 2, _y, size.Width, size.Height);
        Add(rect, null, (canvas, paint) =>
        {
            using var image = SKImage.FromEncodedData(chart.Png);
            if (image is null) return;
            paint.Color = SKColors.Black;
            canvas.DrawImage(image, rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = 0.75f;
            paint.Color = Border;
            canvas.DrawRect(rect, paint);
            paint.Style = SKPaintStyle.Fill;
        });
        _y += size.Height + 5;
        Flow(caption, MarginX);
    }

    // ---- tables --------------------------------------------------------------------------------------------

    /// <summary>A cell: its text, beside the bar when there is one, and the lighter detail line below over the full width.</summary>
    private sealed record CellLayout(TextLayout Text, TextLayout? Detail, int? Meter)
    {
        public float Height => Text.Height + (Detail?.Height ?? 0);
    }

    private sealed class TableLayout
    {
        public required float[] X { get; init; }
        /// <summary>Column widths without the space between columns.</summary>
        public required float[] TextWidths { get; init; }
        public required HAlign[] Align { get; init; }
        public TextLayout? Caption { get; init; }
        public TextLayout[]? Header { get; init; }
        public required List<CellLayout[]> Rows { get; init; }
        public required float HeaderHeight { get; init; }

        /// <summary>A small table stays in one piece; a longer one starts with at least two rows.</summary>
        public float MinimumHeight
        {
            get
            {
                var top = (Caption is null ? 0 : Caption.Height + 2) + HeaderHeight;
                var all = top + Rows.Sum(RowHeight);
                return all <= 170 ? all : top + Rows.Take(2).Sum(RowHeight);
            }
        }

        public static float RowHeight(CellLayout[] row) => row.Max(c => c.Height) + 2 * CellPadY;
    }

    private TableLayout PrepareTable(ReportBlock block)
    {
        IReadOnlyList<ReportColumn> columns;
        IReadOnlyList<IReadOnlyList<ReportCell>> rows;
        string? caption = null;
        var facts = block is KeyValueBlock;
        if (block is KeyValueBlock pairs)
        {
            columns = [new("", Weight: 3), new("", Weight: 7)];
            rows = [.. pairs.Rows.Select(r => (IReadOnlyList<ReportCell>)[r.Label, r.Value])];
        }
        else
        {
            var table = (TableBlock)block;
            (columns, rows, caption) = (table.Columns, table.Rows, table.Caption);
        }

        var widths = ColumnWidths(columns, rows);
        var x = new float[columns.Count];
        for (var i = 1; i < x.Length; i++) x[i] = x[i - 1] + widths[i - 1];

        var header = facts ? null : columns.Select((c, i) => Paragraph(c.Header, HeadSize, Secondary, widths[i] - Pad(columns, i), bold: true, lineFactor: 1.3f)).ToArray();
        return new TableLayout
        {
            X = x,
            TextWidths = [.. columns.Select((_, i) => widths[i] - Pad(columns, i))],
            Align = [.. columns.Select(c => c.Align switch { ColumnAlign.Right => HAlign.Right, ColumnAlign.Center => HAlign.Center, _ => HAlign.Left })],
            Caption = caption is null ? null : Paragraph(caption, BodySize, Ink, bold: true),
            Header = header,
            HeaderHeight = header is null ? 0 : header.Max(h => h.Height) + 2 * CellPadY,
            Rows = [.. rows.Select(row => columns.Select((_, i) => Cell(i < row.Count ? row[i] : "", widths[i] - Pad(columns, i), facts && i == 0)).ToArray())],
        };
    }

    /// <summary>Space to the right of a column; more where right-aligned numbers are followed by left-aligned text.</summary>
    private static float Pad(IReadOnlyList<ReportColumn> columns, int index) =>
        index == columns.Count - 1 ? 0
        : columns[index].Align == ColumnAlign.Right && columns[index + 1].Align == ColumnAlign.Left ? 2 * CellPadX
        : CellPadX;

    private CellLayout Cell(ReportCell cell, float width, bool label)
    {
        var inner = cell.Meter is null ? width : width - MeterWidth - MeterGap;
        return new CellLayout(
            Paragraph(cell.Text, TableSize, label ? Secondary : Ink, inner, cell.Strong, 1.36f),
            cell.Detail is null ? null : Paragraph(cell.Detail, DetailSize, Secondary, width, lineFactor: 1.36f),
            cell.Meter);
    }

    /// <summary>Widths by weight, but no column is narrower than its longest word.</summary>
    private float[] ColumnWidths(IReadOnlyList<ReportColumn> columns, IReadOnlyList<IReadOnlyList<ReportCell>> rows)
    {
        var minimum = new float[columns.Count];
        var atoms = new List<TextAtom>();
        float LongestWord(string text, float size, bool bold)
        {
            atoms.Clear();
            LineBreaker.Tokenize(text, atoms);
            var longest = 0f;
            foreach (var atom in atoms)
                if (atom.Kind == TextAtomKind.Word) longest = Math.Max(longest, _painter.Measure(text.AsSpan(atom.Start, atom.Length), size, bold));
            return longest;
        }

        for (var i = 0; i < columns.Count; i++)
        {
            var width = LongestWord(columns[i].Header, HeadSize, true);
            foreach (var row in rows)
            {
                if (i >= row.Count) continue;
                var cell = row[i];
                // The few words next to a bar ("Not enough data") stay on one line.
                width = Math.Max(width, cell.Meter is null ? LongestWord(cell.Text, TableSize, cell.Strong)
                    : _painter.Measure(cell.Text, TableSize, cell.Strong) + MeterWidth + MeterGap);
                if (cell.Detail is not null) width = Math.Max(width, LongestWord(cell.Detail, DetailSize, false));
            }
            // A path or an id may be longer than any sensible column; it is broken between characters instead.
            minimum[i] = Math.Min(width + Pad(columns, i) + 0.5f, _width * 0.4f);
        }

        var result = new float[columns.Count];
        var isFixed = new bool[columns.Count];
        while (true)
        {
            var available = _width;
            var weight = 0.0;
            for (var i = 0; i < result.Length; i++)
            {
                if (isFixed[i]) available -= minimum[i];
                else weight += columns[i].Weight;
            }
            if (available <= 0 || weight <= 0)
            {
                // Not even the longest words fit next to each other: share the width in proportion to them.
                var sum = minimum.Sum();
                for (var i = 0; i < result.Length; i++) result[i] = _width * minimum[i] / sum;
                return result;
            }
            var changed = false;
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = isFixed[i] ? minimum[i] : (float)(available * columns[i].Weight / weight);
                if (isFixed[i] || result[i] >= minimum[i]) continue;
                isFixed[i] = changed = true;
            }
            if (!changed) return result;
        }
    }

    private void Table(TableLayout table)
    {
        if (table.Caption is { } caption)
        {
            Lines(caption, MarginX, _y, _width);
            _y += caption.Height + 2;
        }
        TableHeader(table);

        foreach (var row in table.Rows)
        {
            var height = TableLayout.RowHeight(row);
            var mustSplit = height > PageCapacity - table.HeaderHeight;
            if (_y + height > _bottom && (!mustSplit || _bottom - _y < 5 * TableSize * LineFactor))
            {
                NewPage();
                TableHeader(table);
            }

            Row(table, row);
        }
    }

    /// <summary>Draws a row. Only a row taller than a whole page is split, between its lines.</summary>
    private void Row(TableLayout table, CellLayout[] row)
    {
        var drawn = new int[row.Length]; // lines per cell, text and detail counted through
        while (true)
        {
            var room = _bottom - _y - 2 * CellPadY + 0.1f;
            var used = 0f;
            for (var i = 0; i < row.Length; i++)
            {
                var cell = row[i];
                var x = MarginX + table.X[i];
                var indent = cell.Meter is null ? 0 : MeterWidth + MeterGap;
                if (cell.Meter is { } meter && drawn[i] == 0) Meter(meter, x, _y + CellPadY + cell.Text.LineHeight / 2);

                var y = 0f;
                Part(cell.Text, 0, indent);
                if (cell.Detail is not null) Part(cell.Detail, cell.Text.Lines.Count, 0);
                used = Math.Max(used, y);

                void Part(TextLayout layout, int before, float shift)
                {
                    var first = drawn[i] - before;
                    if (first < 0 || first >= layout.Lines.Count) return;
                    var fitting = Math.Min(layout.Lines.Count - first, (int)((room - y) / layout.LineHeight));
                    if (fitting <= 0) return;
                    Lines(layout, x + shift, _y + CellPadY + y, table.TextWidths[i] - shift, table.Align[i], first, fitting);
                    y += fitting * layout.LineHeight;
                    drawn[i] += fitting;
                }
            }
            _y += used + 2 * CellPadY;
            var finished = row.Select((cell, i) => drawn[i] >= cell.Text.Lines.Count + (cell.Detail?.Lines.Count ?? 0)).All(done => done);
            if (finished) break;
            NewPage();
            TableHeader(table);
        }
        Rule(MarginX, _y, _width, Border, 0.5f);
    }

    private void TableHeader(TableLayout table)
    {
        if (table.Header is null) return;
        for (var i = 0; i < table.Header.Length; i++)
        {
            var layout = table.Header[i];
            Lines(layout, MarginX + table.X[i], _y + table.HeaderHeight - CellPadY - layout.Height, table.TextWidths[i], table.Align[i]);
        }
        _y += table.HeaderHeight;
        Rule(MarginX, _y, _width, StrongBorder);
    }

    // ---- page furniture ------------------------------------------------------------------------------------

    private void DocumentHeader()
    {
        const float markSize = 38f;
        const float metaWidth = 200f;
        var top = _y;
        Add(new SKRect(MarginX, top, MarginX + markSize, top + markSize), null, (canvas, paint) => DrawMark(canvas, paint, MarginX, top, markSize));

        var x = MarginX + markSize + 12;
        var width = _pageWidth - MarginX - metaWidth - 10 - x;
        var title = Paragraph(_model.Title, 17, Ink, width, bold: true, lineFactor: 1.25f);
        var name = Paragraph(_model.SessionName, 11, Secondary, width, lineFactor: 1.35f);
        Lines(title, x, top, width);
        Lines(name, x, top + title.Height, width);

        var metaX = _pageWidth - MarginX - metaWidth;
        var wordmark = TextLayout.Create(new StyledText()
            .Add("Noise", new TextStyle(11, true, Ink))
            .Add("Trace", new TextStyle(11, true, Accent)), metaWidth, _painter, 1.35f);
        var meta = Paragraph(_model.Tagline + "\n" + _model.GeneratedText + "\n" + _model.VersionText, HeadSize, Secondary, metaWidth);
        Lines(wordmark, metaX, top, metaWidth, HAlign.Right);
        Lines(meta, metaX, top + wordmark.Height, metaWidth, HAlign.Right);

        _y = top + Math.Max(markSize, Math.Max(title.Height + name.Height, wordmark.Height + meta.Height)) + 12;
        Rule(MarginX, _y, _width, Border);
        _y += 1;
    }

    /// <summary>The geometry of assets/brand/logo-mark.svg (256 unit grid).</summary>
    private static void DrawMark(SKCanvas canvas, SKPaint paint, float x, float y, float size)
    {
        canvas.Save();
        canvas.Translate(x, y);
        canvas.Scale(size / 256f);
        paint.Style = SKPaintStyle.Fill;
        paint.Color = new SKColor(0x10, 0x14, 0x18);
        canvas.DrawRoundRect(0, 0, 256, 256, 56, 56, paint);
        paint.Style = SKPaintStyle.Stroke;
        paint.Color = new SKColor(0x3F, 0xD9, 0xC1);
        paint.StrokeWidth = 20;
        paint.StrokeCap = SKStrokeCap.Round;
        paint.StrokeJoin = SKStrokeJoin.Round;
        using (var path = SKPath.ParseSvgPathData("M76 184 V84 L180 184 V98")) canvas.DrawPath(path, paint);
        paint.StrokeWidth = 10;
        canvas.DrawCircle(180, 72, 16, paint);
        paint.StrokeCap = SKStrokeCap.Butt;
        paint.StrokeJoin = SKStrokeJoin.Miter;
        paint.Style = SKPaintStyle.Fill;
        canvas.Restore();
    }

    /// <summary>Running header, origin mark and page numbers, once the number of pages is known.</summary>
    private void Furniture()
    {
        var left = _model.VersionText + " \u00B7 " + _model.GeneratedText;
        for (var i = 0; i < _pages.Count; i++)
        {
            var items = _pages[i].Items;
            void Text(string text, float x, float y, float width, HAlign align)
            {
                var layout = Paragraph(_painter.Ellipsize(text, width, HeadSize), HeadSize, Secondary, width + 2);
                items.Add(new PdfItem(new SKRect(x, y, x + width, y + layout.Height), text, (canvas, paint) =>
                {
                    paint.Style = SKPaintStyle.Fill;
                    layout.Draw(canvas, _painter, paint, x, y, width, align);
                }));
            }

            var markWidth = 0f;
            if (_model.OriginMark is { } mark)
            {
                markWidth = BadgeWidth(mark, 9) + 10;
                var (fill, ink) = Colors(_model.OriginBanner?.Tone ?? ReportTone.Info);
                var rect = new SKRect(_pageWidth - MarginX - BadgeWidth(mark, 9), 25, _pageWidth - MarginX, 41);
                var layout = Paragraph(mark, 9, ink, 400, bold: true);
                items.Add(new PdfItem(rect, mark, (canvas, paint) =>
                {
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = fill;
                    canvas.DrawRoundRect(rect, 2.5f, 2.5f, paint);
                    layout.Draw(canvas, _painter, paint, rect.Left + 5, rect.MidY - layout.LineHeight / 2, layout.Width + 1);
                }));
            }
            if (i > 0) Text(_model.RunningHeader, MarginX, 27, _width - markWidth, HAlign.Left);

            var footerY = _pageHeight - 34;
            Text(left, MarginX, footerY, _width - 90, HAlign.Left);
            Text(string.Format(CultureInfo.InvariantCulture, _model.PageNumberFormat, i + 1, _pages.Count), _pageWidth - MarginX - 90, footerY, 90, HAlign.Right);
        }
    }
}
