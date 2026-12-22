using System.Globalization;
using System.Text;

namespace NoiseTrace.Reporting.Html;

/// <summary>
/// Renders a <see cref="ReportModel"/> as one self-contained HTML document: inline CSS, charts as data URIs, no
/// scripts, no links, no external requests. Well-formed XML as well as HTML, so it can be checked with an XML parser.
/// </summary>
internal static class HtmlReportRenderer
{
    public static void Render(ReportModel model, TextWriter output)
    {
        var writer = new Writer(output);
        writer.Document(model);
    }

    private sealed class Writer(TextWriter output)
    {
        public void Document(ReportModel model)
        {
            var simulated = model.OriginMark is null ? "" : model.OriginMark + " \u00B7 ";
            output.Write("<!DOCTYPE html>\n<html lang=\"");
            Text(model.Language);
            output.Write("\">\n<head>\n<meta charset=\"utf-8\"/>\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"/>\n");
            // A report never needs the network; the policy makes the browser enforce it.
            output.Write("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'\"/>\n");
            output.Write("<meta name=\"generator\" content=\"");
            Text(model.VersionText);
            output.Write("\"/>\n<title>");
            Text(simulated + model.Title + " \u00B7 " + model.SessionName);
            output.Write("</title>\n<style>");
            output.Write(Css);
            output.Write("@page{size:");
            output.Write(model.Paper == PaperSize.Letter ? "Letter" : "A4");
            output.Write(";margin:16mm 15mm}\n</style>\n</head>\n<body>\n");

            if (model.OriginMark is not null)
                Element("div", "origin " + OriginClass(model), model.OriginMark);

            output.Write("<div class=\"page\">\n<header>\n");
            output.Write(Mark);
            output.Write("<div class=\"title\">\n");
            Element("h1", null, model.Title);
            Element("p", "session", model.SessionName);
            output.Write("</div>\n<div class=\"meta\">");
            output.Write("<span class=\"wordmark\">Noise<b>Trace</b></span>");
            Element("span", null, model.Tagline);
            Element("span", null, model.GeneratedText);
            Element("span", null, model.VersionText);
            output.Write("</div>\n</header>\n");

            if (model.OriginBanner is { } banner) Callout(banner, "banner");

            output.Write("<main>\n");
            foreach (var section in model.Sections) Section(section, model);
            output.Write("</main>\n<footer>\n");
            foreach (var line in model.Footer) Element("p", null, line);
            output.Write("</footer>\n</div>\n</body>\n</html>\n");
        }

        private static string OriginClass(ReportModel model) =>
            model.OriginBanner?.Tone == ReportTone.Simulated ? "simulated" : "info";

        private void Section(ReportSection section, ReportModel model)
        {
            output.Write("<section id=\"");
            Text(section.Id);
            output.Write("\">\n<h2><span>");
            Text(section.Title);
            output.Write("</span>");
            if (model.OriginMark is not null) Element("span", "badge " + OriginClass(model), model.OriginMark);
            output.Write("</h2>\n");

            var open = false;
            foreach (var block in section.Blocks)
            {
                if (block is HeadingBlock)
                {
                    if (open) output.Write("</article>\n");
                    output.Write("<article>\n");
                    open = true;
                }
                Block(block);
            }
            if (open) output.Write("</article>\n");
            output.Write("</section>\n");
        }

        private void Block(ReportBlock block)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    output.Write("<h3><span>");
                    Text(heading.Text);
                    output.Write("</span>");
                    if (heading.Badge is not null) Element("span", "badge " + Tone(heading.BadgeTone), heading.Badge);
                    output.Write("</h3>\n");
                    break;
                case ParagraphBlock paragraph:
                    if (paragraph.Label is not null) Element("h4", null, paragraph.Label);
                    Element("p", paragraph.Style switch { ParagraphStyle.Lead => "lead", ParagraphStyle.Muted => "muted", _ => null }, paragraph.Text);
                    break;
                case CalloutBlock callout:
                    Callout(callout, "callout");
                    break;
                case ListBlock list:
                    if (list.Label is not null) Element("h4", null, list.Label);
                    output.Write("<ul>\n");
                    foreach (var item in list.Items) Element("li", null, item);
                    output.Write("</ul>\n");
                    break;
                case KeyValueBlock table:
                    output.Write("<table class=\"facts\"><tbody>\n");
                    foreach (var row in table.Rows)
                    {
                        output.Write("<tr>");
                        output.Write("<th scope=\"row\">");
                        Text(row.Label);
                        output.Write("</th><td>");
                        Text(row.Value);
                        output.Write("</td></tr>\n");
                    }
                    output.Write("</tbody></table>\n");
                    break;
                case TableBlock table:
                    Table(table);
                    break;
                case LevelBlock level:
                    output.Write("<p class=\"level\"><b>");
                    Text(level.Label);
                    output.Write("</b> ");
                    Meter(level.Level);
                    Text(level.LevelText);
                    output.Write("</p>\n");
                    break;
                case ChartBlock chart:
                    output.Write("<figure id=\"chart-");
                    Text(chart.Id);
                    output.Write(string.Create(CultureInfo.InvariantCulture, $"\"><img width=\"{chart.PixelWidth}\" height=\"{chart.PixelHeight}\" alt=\""));
                    Text(chart.AltText);
                    output.Write("\" src=\"data:image/png;base64,");
                    output.Write(Convert.ToBase64String(chart.Png));
                    output.Write("\"/><figcaption>");
                    Text(chart.Caption);
                    output.Write("</figcaption></figure>\n");
                    break;
                default:
                    throw new NotSupportedException($"Unknown report block '{block.GetType().Name}'.");
            }
        }

        private void Table(TableBlock table)
        {
            output.Write("<div class=\"scroll\"><table class=\"data\">\n");
            if (table.Caption is not null) Element("caption", null, table.Caption);
            var total = table.Columns.Sum(c => c.Weight);
            output.Write("<colgroup>");
            foreach (var column in table.Columns)
                output.Write(string.Create(CultureInfo.InvariantCulture, $"<col style=\"width:{100 * column.Weight / total:0.#}%\"/>"));
            output.Write("</colgroup>\n<thead><tr>");
            foreach (var column in table.Columns)
            {
                output.Write("<th scope=\"col\"" + Align(column.Align) + ">");
                Text(column.Header);
                output.Write("</th>");
            }
            output.Write("</tr></thead>\n<tbody>\n");
            foreach (var row in table.Rows)
            {
                output.Write("<tr>");
                for (var i = 0; i < table.Columns.Count; i++)
                {
                    output.Write("<td" + Align(table.Columns[i].Align) + ">");
                    if (i < row.Count) Cell(row[i]);
                    output.Write("</td>");
                }
                output.Write("</tr>\n");
            }
            output.Write("</tbody></table></div>\n");
        }

        private void Cell(ReportCell cell)
        {
            if (cell.Strong) output.Write("<b>");
            if (cell.Meter is { } meter)
            {
                // Bar and first words stay on one line.
                output.Write("<span class=\"meter\">");
                Meter(meter);
                output.Write("<span>");
                Text(cell.Text);
                output.Write("</span></span>");
            }
            else
            {
                Text(cell.Text);
            }
            if (cell.Strong) output.Write("</b>");
            if (cell.Detail is not null) Element("small", null, cell.Detail);
        }

        /// <summary>Four-step bar; decorative, because the word stands next to it.</summary>
        private void Meter(int level)
        {
            output.Write("<span class=\"bar\" aria-hidden=\"true\">");
            for (var i = 0; i < 3; i++) output.Write(i < level ? "<i class=\"on\"></i>" : "<i></i>");
            output.Write("</span>");
        }

        private void Callout(CalloutBlock callout, string kind)
        {
            output.Write("<div class=\"" + kind + " " + Tone(callout.Tone) + "\" role=\"note\">");
            Element("strong", null, callout.Title);
            Element("p", null, callout.Text);
            output.Write("</div>\n");
        }

        private static string Align(ColumnAlign align) => align switch
        {
            ColumnAlign.Right => " class=\"r\"",
            ColumnAlign.Center => " class=\"c\"",
            _ => "",
        };

        private static string Tone(ReportTone tone) => tone switch
        {
            ReportTone.Info or ReportTone.Notice => "info",
            ReportTone.Attention => "attention",
            ReportTone.Critical => "critical",
            ReportTone.Simulated => "simulated",
            _ => "neutral",
        };

        private void Element(string name, string? cssClass, string text)
        {
            output.Write('<');
            output.Write(name);
            if (cssClass is not null)
            {
                output.Write(" class=\"");
                output.Write(cssClass);
                output.Write('"');
            }
            output.Write('>');
            Text(text);
            output.Write("</");
            output.Write(name);
            output.Write(name is "span" or "strong" or "small" ? ">" : ">\n");
        }

        /// <summary>Escapes for text and double-quoted attributes; control characters that XML forbids are dropped.</summary>
        private void Text(string text)
        {
            foreach (var rune in text.EnumerateRunes())
            {
                switch (rune.Value)
                {
                    case '&': output.Write("&amp;"); break;
                    case '<': output.Write("&lt;"); break;
                    case '>': output.Write("&gt;"); break;
                    case '"': output.Write("&quot;"); break;
                    case '\'': output.Write("&#39;"); break;
                    case < 0x20 and not ('\n' or '\t'): break;
                    case 0xFFFE or 0xFFFF: break;
                    default: output.Write(rune.ToString()); break;
                }
            }
        }
    }

    /// <summary>The geometry of assets/brand/logo-mark.svg.</summary>
    private const string Mark =
        "<svg class=\"mark\" xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 256 256\" width=\"44\" height=\"44\" aria-hidden=\"true\">" +
        "<rect width=\"256\" height=\"256\" rx=\"56\" fill=\"#101418\"/>" +
        "<path d=\"M76 184 V84 L180 184 V98\" fill=\"none\" stroke=\"#3FD9C1\" stroke-width=\"20\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>" +
        "<circle cx=\"180\" cy=\"72\" r=\"16\" fill=\"none\" stroke=\"#3FD9C1\" stroke-width=\"10\"/></svg>\n";

    /// <summary>Light tokens of docs/DESIGN.md. Small text uses TextSecondary, because TextMuted is too faint on paper.</summary>
    private const string Css = """

        :root{--text:#161a1e;--secondary:#4a545e;--muted:#626d77;--border:#dce0e4;--strong:#bec6cd;--raised:#f7f8fa;--accent:#09796b;
        --violet:#5e4ad4;--violet-bg:#e7e3fb;--orange:#8f500b;--orange-bg:#faebd9;--red:#b02436;--red-bg:#fadde0;--blue:#1a68ae;--blue-bg:#ddecf9}
        *{box-sizing:border-box}
        html{-webkit-text-size-adjust:100%}
        body{margin:0;background:#f4f5f7;color:var(--text);font:14px/1.5 Inter,"Segoe UI Variable Text","Segoe UI","Microsoft YaHei UI","Microsoft YaHei","PingFang SC","Noto Sans CJK SC",sans-serif;font-variant-numeric:tabular-nums}
        .page{max-width:860px;margin:24px auto;padding:36px 44px;background:#fff;border:1px solid var(--border);border-radius:6px}
        .origin{position:sticky;top:0;z-index:1;padding:7px 16px;text-align:center;font-weight:600;letter-spacing:.04em}
        .origin.simulated{background:var(--violet);color:#fff}
        .origin.info{background:var(--blue);color:#fff}
        header{display:flex;align-items:center;gap:16px;padding-bottom:20px;border-bottom:1px solid var(--border)}
        .mark{flex:none}
        .title{flex:1;min-width:0}
        h1{margin:0;font-size:22px;font-weight:600;line-height:1.3}
        .session{margin:2px 0 0;color:var(--secondary);font-size:15px;overflow-wrap:anywhere}
        .meta{flex:none;max-width:45%;display:flex;flex-direction:column;text-align:right;font-size:12px;color:var(--secondary)}
        .wordmark{font-size:14px;font-weight:600;color:var(--text)}
        .wordmark b{font-weight:600;color:var(--accent)}
        h2{display:flex;align-items:center;gap:10px;margin:36px 0 12px;padding-bottom:6px;border-bottom:1px solid var(--border);font-size:18px;font-weight:600;line-height:1.35}
        h3{display:flex;align-items:center;gap:10px;margin:0 0 4px;font-size:15.5px;font-weight:600;line-height:1.4}
        h4{margin:14px 0 3px;font-size:13px;font-weight:600}
        article{margin:0 0 28px;padding:0 0 0 14px;border-left:2px solid var(--border)}
        p{margin:0 0 8px;overflow-wrap:anywhere;white-space:pre-line}
        .lead{font-size:16.5px;line-height:1.45}
        .muted,figcaption,small{color:var(--secondary);font-size:12.5px}
        ul{margin:0 0 10px;padding-left:20px}
        li{margin:2px 0;overflow-wrap:anywhere}
        .badge{flex:none;padding:1px 7px;border-radius:4px;font-size:12px;font-weight:600;line-height:1.6;white-space:nowrap}
        .neutral{background:#e7eaed;color:var(--secondary)}
        .info{background:var(--blue-bg);color:var(--blue)}
        .attention{background:var(--orange-bg);color:var(--orange)}
        .critical{background:var(--red-bg);color:var(--red)}
        .simulated{background:var(--violet-bg);color:#4a37b8}
        .callout,.banner{margin:0 0 12px;padding:10px 14px;border:1px solid currentColor;border-radius:6px}
        .banner{margin:20px 0 0;border-width:2px}
        .banner strong{font-size:17px;letter-spacing:.03em}
        .callout p,.banner p{margin:2px 0 0;color:var(--text)}
        .scroll{overflow-x:auto;margin:10px 0 12px}
        table{width:100%;border-collapse:collapse;font-size:13px;line-height:1.45}
        th,td{padding:5px 10px 5px 0;text-align:left;vertical-align:top;border-bottom:1px solid var(--border);overflow-wrap:break-word;white-space:pre-line}
        th:last-child,td:last-child{padding-right:0}
        thead th{vertical-align:bottom;border-bottom-color:var(--strong);font-size:12px;font-weight:600;color:var(--secondary)}
        td b{font-weight:600}
        .r{text-align:right}
        .c{text-align:center}
        .r+td:not(.r),.r+th:not(.r){padding-left:10px}
        .facts th{width:30%;font-weight:400;color:var(--secondary)}
        caption{padding:4px 0;text-align:left;font-weight:600}
        small{display:block}
        .meter{display:flex;gap:8px}
        .meter .bar{margin-top:.45em}
        .bar{flex:none;display:inline-flex;gap:2px}
        .bar i{width:12px;height:6px;border-radius:1.5px;background:#d2d7dc}
        .bar i.on{background:var(--accent)}
        .level{display:flex;align-items:center;gap:8px;margin-top:8px}
        .level b{font-weight:600}
        figure{margin:14px 0 20px}
        figure img{display:block;width:100%;height:auto;border:1px solid var(--border);border-radius:4px}
        figcaption{margin-top:6px}
        footer{margin-top:36px;padding-top:12px;border-top:1px solid var(--border);font-size:12px;color:var(--secondary)}
        footer p{margin:0 0 2px}
        @media(max-width:640px){.page{margin:0;padding:20px 16px;border:0;border-radius:0}header{flex-wrap:wrap}.meta{max-width:none;width:100%;text-align:left}}
        @media print{
        body{background:#fff;font-size:10pt;-webkit-print-color-adjust:exact;print-color-adjust:exact}
        .page{max-width:none;margin:0;padding:0;border:0}
        .origin{position:static;margin-bottom:14px}
        table{font-size:9pt}
        small,.muted,figcaption{font-size:8.5pt}
        .scroll{overflow:visible}
        h2,h3,h4,caption{break-after:avoid}
        h2{margin-top:24px}
        tr,figure,.callout,.banner,.level{break-inside:avoid}
        thead{display:table-header-group}
        p,li{orphans:2;widows:2}
        }

        """;
}
