using System.Text;
using NoiseTrace.Reporting.Fonts;
using SkiaSharp;

namespace NoiseTrace.Reporting.Text;

/// <summary>Appearance of a stretch of text.</summary>
internal readonly record struct TextStyle(float Size, bool Bold, SKColor Color);

/// <summary>A paragraph made of differently styled runs ("<b>Observed:</b> a steady tone ...").</summary>
internal sealed class StyledText
{
    private readonly List<(string Text, TextStyle Style)> _runs = [];

    public IReadOnlyList<(string Text, TextStyle Style)> Runs => _runs;

    public bool IsEmpty => _runs.Count == 0;

    public static StyledText Plain(string text, TextStyle style) => new StyledText().Add(text, style);

    public StyledText Add(string? text, TextStyle style)
    {
        if (!string.IsNullOrEmpty(text)) _runs.Add((text, style));
        return this;
    }
}

/// <summary>Part of a line drawn with one style and one typeface.</summary>
internal sealed class LinePiece
{
    public required int Start { get; init; }
    public required int Length { get; set; }
    public required TextStyle Style { get; init; }
    public required SKTypeface Typeface { get; init; }
    public required float X { get; init; }
    public required float Width { get; set; }
}

internal sealed class LaidOutLine
{
    public List<LinePiece> Pieces { get; } = [];
    public float Width { get; set; }
}

/// <summary>
/// A paragraph broken into lines that fit a width: greedy filling over the atoms of <see cref="LineBreaker"/>,
/// per-run font fallback, and character-level breaking as a last resort for a token wider than the whole line.
/// Immutable once created; drawing needs the same <see cref="TextPainter"/> family of fonts.
/// </summary>
internal sealed class TextLayout
{
    private readonly string _text;

    private TextLayout(string text, List<LaidOutLine> lines, float lineHeight, float baselineOffset)
    {
        _text = text;
        Lines = lines;
        LineHeight = lineHeight;
        BaselineOffset = baselineOffset;
        var width = 0f;
        foreach (var line in lines) width = Math.Max(width, line.Width);
        Width = width;
    }

    public IReadOnlyList<LaidOutLine> Lines { get; }

    public float LineHeight { get; }

    /// <summary>Distance from the top of a line box to its baseline.</summary>
    public float BaselineOffset { get; }

    /// <summary>Width of the widest line.</summary>
    public float Width { get; }

    public float Height => Lines.Count * LineHeight;

    /// <summary>The characters of a line as drawn (used for the document's plain-text record).</summary>
    public string LineText(int line)
    {
        var builder = new StringBuilder();
        foreach (var piece in Lines[line].Pieces) builder.Append(_text, piece.Start, piece.Length);
        return builder.ToString();
    }

    public static TextLayout Create(StyledText text, float maxWidth, TextPainter painter, float lineHeightFactor = 1.4f)
    {
        var builder = new StringBuilder();
        var styles = new List<(int End, TextStyle Style)>();
        var maxSize = 0f;
        foreach (var (runText, style) in text.Runs)
        {
            builder.Append(runText);
            styles.Add((builder.Length, style));
            maxSize = Math.Max(maxSize, style.Size);
        }
        if (maxSize <= 0) maxSize = 10;
        var full = builder.ToString();

        var metrics = painter.Metrics(maxSize);
        var lineHeight = MathF.Max(maxSize * lineHeightFactor, metrics.Ascent + metrics.Descent);
        var baseline = (lineHeight - (metrics.Ascent + metrics.Descent)) / 2 + metrics.Ascent;

        var lines = new List<LaidOutLine>();
        if (full.Length == 0) return new TextLayout(full, lines, lineHeight, baseline);

        var worker = new Worker(full, styles, Math.Max(maxWidth, 1f), painter, lines);
        worker.Run();
        return new TextLayout(full, lines, lineHeight, baseline);
    }

    /// <summary>Convenience for single-style text.</summary>
    public static TextLayout Create(string text, TextStyle style, float maxWidth, TextPainter painter, float lineHeightFactor = 1.4f) =>
        Create(StyledText.Plain(text, style), maxWidth, painter, lineHeightFactor);

    /// <summary>
    /// Draws lines [<paramref name="firstLine"/>, firstLine + <paramref name="lineCount"/>) with the top of the
    /// first drawn line at <paramref name="y"/>. <paramref name="width"/> is the box used for alignment.
    /// </summary>
    public void Draw(SKCanvas canvas, TextPainter painter, SKPaint paint, float x, float y, float width,
        HAlign align = HAlign.Left, int firstLine = 0, int lineCount = int.MaxValue)
    {
        var last = (int)Math.Min((long)firstLine + lineCount, Lines.Count);
        for (var i = firstLine; i < last; i++)
        {
            var line = Lines[i];
            var offset = align switch
            {
                HAlign.Center => (width - line.Width) / 2,
                HAlign.Right => width - line.Width,
                _ => 0f,
            };
            var baseline = y + (i - firstLine) * LineHeight + BaselineOffset;
            foreach (var piece in line.Pieces)
            {
                paint.Color = piece.Style.Color;
                painter.DrawRun(canvas, _text.Substring(piece.Start, piece.Length), piece.Typeface, piece.Style.Size, x + offset + piece.X, baseline, paint);
            }
        }
    }

    private sealed class Worker(string text, List<(int End, TextStyle Style)> styles, float maxWidth, TextPainter painter,
        List<LaidOutLine> lines)
    {
        private readonly List<TextAtom> _atoms = [];
        private readonly List<FontRun> _fontRuns = [];
        private readonly List<Segment> _segments = [];
        private readonly List<Segment> _pendingSpaces = [];
        private readonly List<(int Start, int Length)> _graphemes = [];
        private LaidOutLine _line = new();
        private float _pendingSpaceWidth;

        private readonly record struct Segment(int Start, int Length, TextStyle Style, SKTypeface Typeface, float Width);

        public void Run()
        {
            LineBreaker.Tokenize(text, _atoms);

            foreach (var atom in _atoms)
            {
                switch (atom.Kind)
                {
                    case TextAtomKind.NewLine:
                        FinishLine(); // "a\n\nb" keeps its empty line; a trailing "\n" adds nothing
                        break;

                    case TextAtomKind.Space:
                        if (_line.Pieces.Count == 0) break; // no leading spaces after a wrap
                        Measure(atom.Start, atom.Length, _pendingSpaces);
                        _pendingSpaceWidth = 0;
                        foreach (var s in _pendingSpaces) _pendingSpaceWidth += s.Width;
                        break;

                    default:
                        _segments.Clear();
                        Measure(atom.Start, atom.Length, _segments);
                        var width = 0f;
                        foreach (var s in _segments) width += s.Width;

                        if (_line.Pieces.Count > 0 && _line.Width + _pendingSpaceWidth + width > maxWidth + 0.01f)
                            FinishLine();

                        if (_line.Pieces.Count == 0 && width > maxWidth + 0.01f)
                        {
                            PlaceOversized(atom);
                        }
                        else
                        {
                            foreach (var s in _pendingSpaces) Append(s);
                            ClearPending();
                            foreach (var s in _segments) Append(s);
                        }
                        break;
                }
            }

            if (_line.Pieces.Count > 0) lines.Add(_line);
        }

        private void ClearPending()
        {
            _pendingSpaces.Clear();
            _pendingSpaceWidth = 0;
        }

        private void FinishLine()
        {
            lines.Add(_line);
            _line = new LaidOutLine();
            ClearPending();
        }

        /// <summary>Splits [start, start + length) by style and by typeface and measures each part.</summary>
        private void Measure(int start, int length, List<Segment> output)
        {
            output.Clear();
            var end = start + length;
            var position = start;
            var styleIndex = 0;
            while (position < end)
            {
                while (styleIndex < styles.Count - 1 && styles[styleIndex].End <= position) styleIndex++;
                var style = styles[styleIndex].Style;
                var sliceEnd = Math.Min(end, Math.Max(styles[styleIndex].End, position + 1));
                // Never cut a surrogate pair in two at a style boundary.
                if (sliceEnd < end && char.IsLowSurrogate(text[sliceEnd])) sliceEnd++;

                _fontRuns.Clear();
                var slice = text.AsSpan(position, sliceEnd - position);
                painter.Fonts.Split(slice, style.Bold, _fontRuns);
                foreach (var run in _fontRuns)
                {
                    var width = painter.Font(run.Typeface, style.Size).MeasureText(slice.Slice(run.Start, run.Length));
                    output.Add(new Segment(position + run.Start, run.Length, style, run.Typeface, width));
                }
                position = sliceEnd;
            }
        }

        private void Append(Segment segment)
        {
            if (_line.Pieces.Count > 0)
            {
                var last = _line.Pieces[^1];
                if (last.Start + last.Length == segment.Start && ReferenceEquals(last.Typeface, segment.Typeface) &&
                    last.Style == segment.Style)
                {
                    last.Length += segment.Length;
                    last.Width += segment.Width;
                    _line.Width += segment.Width;
                    return;
                }
            }
            _line.Pieces.Add(new LinePiece
            {
                Start = segment.Start,
                Length = segment.Length,
                Style = segment.Style,
                Typeface = segment.Typeface,
                X = _line.Width,
                Width = segment.Width,
            });
            _line.Width += segment.Width;
        }

        /// <summary>A single token wider than the line (a path, a key, a long id): break it between characters.</summary>
        private void PlaceOversized(TextAtom atom)
        {
            ClearPending();
            _graphemes.Clear();
            LineBreaker.SplitGraphemes(text, atom.Start, atom.Length, _graphemes);
            var unit = new List<Segment>();
            foreach (var (start, length) in _graphemes)
            {
                Measure(start, length, unit);
                var width = 0f;
                foreach (var s in unit) width += s.Width;
                if (_line.Pieces.Count > 0 && _line.Width + width > maxWidth + 0.01f) FinishLine();
                foreach (var s in unit) Append(s);
            }
        }
    }
}
