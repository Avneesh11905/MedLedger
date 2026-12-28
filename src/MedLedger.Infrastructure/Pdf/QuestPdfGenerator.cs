using MedLedger.Core.Ports;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MedLedger.Infrastructure.Pdf;

public sealed class QuestPdfGenerator : IPdfGenerator
{
    static QuestPdfGenerator()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    private static readonly ImageGenerationSettings PreviewImageSettings = new()
    {
        ImageFormat = ImageFormat.Png,
        RasterDpi = 150
    };

    public byte[] GenerateConsultationPdf(ConsultationPdfModel m)
        => BuildConsultationDocument(m).GeneratePdf();

    public IReadOnlyList<byte[]> RenderConsultationPreviewPages(ConsultationPdfModel m)
        => BuildConsultationDocument(m).GenerateImages(PreviewImageSettings).ToList();

    private static Document BuildConsultationDocument(ConsultationPdfModel m)
    {
        var pageSize = string.Equals(m.PaperSize, "A5", StringComparison.OrdinalIgnoreCase)
            ? PageSizes.A5 : PageSizes.A4;

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(pageSize);
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(9.5f).FontColor(Colors.Grey.Darken4));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        if (!string.IsNullOrWhiteSpace(m.ClinicLogoAbsPath) && File.Exists(m.ClinicLogoAbsPath))
                        {
                            row.ConstantItem(46).Height(46).Image(m.ClinicLogoAbsPath).FitArea();
                            row.ConstantItem(10);
                        }
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text(m.ClinicName).FontSize(15).Bold().FontColor(Colors.Teal.Darken3);
                            var sub = string.Join(" • ", new[] { m.ClinicAddress, m.ClinicPhone, string.IsNullOrWhiteSpace(m.ClinicRegNo) ? null : $"Reg #{m.ClinicRegNo}" }.Where(s => !string.IsNullOrWhiteSpace(s)));
                            if (!string.IsNullOrWhiteSpace(sub)) c.Item().Text(sub).FontSize(8).FontColor(Colors.Grey.Darken1);
                            var docLine = string.Join(" • ", new[] { m.DoctorName, m.DoctorQualification, string.IsNullOrWhiteSpace(m.DoctorRegNo) ? null : $"Reg #{m.DoctorRegNo}", m.DoctorPhone }.Where(s => !string.IsNullOrWhiteSpace(s)));
                            c.Item().Text(docLine).FontSize(8.5f).SemiBold();
                        });
                        row.ConstantItem(130).AlignRight().Column(c =>
                        {
                            c.Item().Text($"Report: {m.ReportCode}").FontSize(8).SemiBold();
                            c.Item().Text($"Date: {m.VisitDateLocal}").FontSize(8);
                        });
                    });
                    col.Item().PaddingVertical(6).LineHorizontal(1).LineColor(Colors.Teal.Lighten2);
                });

                page.Content().Column(col =>
                {
                    col.Spacing(8);
                    col.Item().Background(Colors.Grey.Lighten4).Padding(8).Row(r =>
                    {
                        r.RelativeItem().Text(t =>
                        {
                            t.Span("Patient: ").Bold();
                            t.Span($"{m.PatientName} ({m.PatientCode})");
                        });
                        r.ConstantItem(140).AlignRight().Text(m.AgeSexText);
                    });

                    if (!string.IsNullOrWhiteSpace(m.VitalsSummary))
                        col.Item().Text(t =>
                        {
                            t.DefaultTextStyle(x => x.FontSize(8.5f));
                            t.Span("Vitals: ").Bold();
                            t.Span(m.VitalsSummary);
                        });

                    if (!string.IsNullOrWhiteSpace(m.ChiefComplaint))
                        col.Item().Text(t => { t.Span("Chief Complaint: ").Bold(); t.Span(m.ChiefComplaint); });

                    col.Item().Column(c =>
                    {
                        c.Item().Text("DIAGNOSIS").FontSize(9).Bold().FontColor(Colors.Teal.Darken3);
                        c.Item().Text(string.IsNullOrWhiteSpace(m.DiagnosisSummary) ? "—" : m.DiagnosisSummary).SemiBold();
                        if (!string.IsNullOrWhiteSpace(m.ClinicalNotes))
                            c.Item().Text($"Notes: {m.ClinicalNotes}").FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                    });

                    RenderRxSection(col, "MEDICATION DISPENSED AT CLINIC", m.InClinicItems);
                    RenderRxSection(col, "TO PURCHASE FROM EXTERNAL MEDICAL STORE", m.ExternalItems);

                    if (!string.IsNullOrWhiteSpace(m.FollowUpDate))
                        col.Item().PaddingTop(4).Text(t => { t.Span("Follow-up Date: ").Bold(); t.Span(m.FollowUpDate); });

                    if (!string.IsNullOrWhiteSpace(m.BillingSummaryText))
                    {
                        col.Item().PaddingTop(8).Background(Colors.Teal.Lighten5).Padding(8).Column(c =>
                        {
                            c.Item().Text("FEES & PAYMENT").FontSize(8.5f).Bold().FontColor(Colors.Teal.Darken3);
                            c.Item().Text(m.BillingSummaryText).FontSize(8.5f).SemiBold();
                        });
                    }

                    if (m.Addendums.Count > 0)
                    {
                        col.Item().PaddingTop(6).Column(c =>
                        {
                            c.Item().Text("ADDENDUMS").FontSize(9).Bold().FontColor(Colors.Orange.Darken3);
                            foreach (var a in m.Addendums)
                                c.Item().Text($"[{a.CreatedAtLocal}] {a.AuthorName}: {a.NoteText}").FontSize(8);
                        });
                    }

                    col.Item().PaddingTop(28).AlignRight().Column(c =>
                    {
                        c.Item().Text("_____________________________");
                        c.Item().AlignCenter().Text(m.DoctorName).SemiBold().FontSize(9);
                    });
                });

                page.Footer().AlignCenter().Text(
                    $"Generated: {m.GeneratedAtLocal} • Computer-generated summary; consult your doctor before altering dosage.")
                    .FontSize(7).FontColor(Colors.Grey.Darken1);
            });
        });
    }

    private static void RenderRxSection(ColumnDescriptor col, string title, IReadOnlyList<PdfPrescriptionLine> items)
    {
        if (items.Count == 0) return;
        col.Item().PaddingTop(4).Column(c =>
        {
            c.Item().Text(title).FontSize(8.5f).Bold().FontColor(Colors.Teal.Darken3);
            c.Item().PaddingTop(2).Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn(3.2f);
                    cols.RelativeColumn(1.2f);
                    cols.RelativeColumn(1.0f);
                    cols.RelativeColumn(1.1f);
                    cols.RelativeColumn(1.2f);
                    cols.RelativeColumn(1.4f);
                    cols.RelativeColumn(2.0f);
                });
                table.Header(h =>
                {
                    foreach (var lbl in new[] { "Medicine", "Dosage", "Route", "Freq", "Duration", "Qty", "Instructions" })
                        h.Cell().Background(Colors.Teal.Lighten5).Padding(3).Text(lbl).FontSize(7.5f).Bold();
                });
                foreach (var it in items)
                {
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(it.MedicineName).FontSize(8);
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(it.Dosage).FontSize(8);
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(it.Route).FontSize(8);
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(it.Frequency).FontSize(8);
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(it.Duration).FontSize(8);
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(it.QuantityText).FontSize(8);
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(it.Instructions).FontSize(8);
                }
            });
        });
    }

    public byte[] GenerateAnalyticsPdf(AnalyticsPdfModel m)
    {
        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(8.5f).FontColor(Colors.Grey.Darken4));

                // Header matching invoice quality
                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        if (!string.IsNullOrWhiteSpace(m.ClinicLogoAbsPath) && File.Exists(m.ClinicLogoAbsPath))
                        {
                            row.ConstantItem(44).Height(44).Image(m.ClinicLogoAbsPath).FitArea();
                            row.ConstantItem(10);
                        }
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text(m.ClinicName).FontSize(15).Bold().FontColor(Colors.Teal.Darken3);
                            var meta = string.Join("  •  ", new[]
                            {
                                m.ClinicAddress,
                                m.ClinicPhone,
                                string.IsNullOrWhiteSpace(m.ClinicRegNo) ? null : $"Reg #{m.ClinicRegNo}"
                            }.Where(s => !string.IsNullOrWhiteSpace(s)));
                            if (!string.IsNullOrWhiteSpace(meta))
                                c.Item().Text(meta).FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                            if (!string.IsNullOrWhiteSpace(m.Subtitle))
                                c.Item().PaddingTop(1).Text(m.Subtitle).FontSize(8).SemiBold().FontColor(Colors.Grey.Darken2);
                        });
                        row.ConstantItem(190).Column(c =>
                        {
                            c.Item().Text(t =>
                            {
                                t.AlignRight();
                                t.Span(m.Title.ToUpperInvariant()).FontSize(11).Bold().FontColor(Colors.Teal.Darken4);
                            });
                            c.Item().PaddingTop(2).Text(t =>
                            {
                                t.AlignRight();
                                t.Span(m.DateRangeText).FontSize(8).SemiBold().FontColor(Colors.Grey.Darken2);
                            });
                            c.Item().PaddingTop(3).Row(sr =>
                            {
                                sr.RelativeItem();
                                sr.AutoItem().Background(Colors.Teal.Lighten5).Border(0.5f).BorderColor(Colors.Teal.Lighten2)
                                    .PaddingHorizontal(8).PaddingVertical(2)
                                    .Text("ANALYTICS SUMMARY").FontSize(6.5f).Bold().FontColor(Colors.Teal.Darken3);
                            });
                        });
                    });
                    col.Item().PaddingTop(8).PaddingBottom(10).LineHorizontal(1.5f).LineColor(Colors.Teal.Darken2);
                });

                page.Content().Column(col =>
                {
                    col.Spacing(12);

                    // KPI cards (rows of up to 4 cards, colored top accent bar + subtext)
                    var perRow = m.Kpis.Count >= 5 && m.Kpis.Count % 4 != 0 && m.Kpis.Count <= 5 ? m.Kpis.Count : 4;
                    foreach (var rowChunk in m.Kpis.Chunk(perRow))
                    {
                        col.Item().Row(r =>
                        {
                            r.Spacing(8);
                            foreach (var kpi in rowChunk)
                            {
                                var accent = string.IsNullOrWhiteSpace(kpi.AccentHex) ? "#0F766E" : kpi.AccentHex;
                                r.RelativeItem().Border(0.75f).BorderColor(Colors.Grey.Lighten2).Column(kc =>
                                {
                                    kc.Item().Height(3).Background(accent);
                                    kc.Item().Background(Colors.Grey.Lighten5).PaddingHorizontal(9).PaddingVertical(8).Column(body =>
                                    {
                                        body.Item().Text(kpi.Label).FontSize(7).SemiBold().FontColor(Colors.Grey.Darken1);
                                        body.Item().PaddingTop(2).Text(kpi.Value).FontSize(12).Bold().FontColor(accent);
                                        if (!string.IsNullOrWhiteSpace(kpi.Subtext))
                                            body.Item().PaddingTop(1).Text(kpi.Subtext).FontSize(6.5f).FontColor(Colors.Grey.Darken1);
                                    });
                                });
                            }
                            for (var pad = rowChunk.Length; pad < perRow; pad++)
                                r.RelativeItem();
                        });
                    }

                    // Key Insights Banner
                    if (m.Insights is { Count: > 0 })
                    {
                        col.Item().Border(0.75f).BorderColor("#99F6E4").Background("#F0FDFA").PaddingHorizontal(10).PaddingVertical(8).Column(ic =>
                        {
                            ic.Spacing(2);
                            ic.Item().Text("KEY INSIGHTS").FontSize(7.5f).Bold().FontColor("#0F766E");
                            foreach (var line in m.Insights)
                                ic.Item().Text($"• {line}").FontSize(8).FontColor("#134E4A");
                        });
                    }

                    // Vector Charts (side-by-side when 2 charts)
                    if (m.Charts is { Count: > 0 })
                    {
                        foreach (var chartPair in m.Charts.Chunk(2))
                        {
                            col.Item().Row(cr =>
                            {
                                cr.Spacing(10);
                                foreach (var chart in chartPair)
                                {
                                    cr.RelativeItem().Border(0.75f).BorderColor(Colors.Grey.Lighten2).Padding(10).Column(cc =>
                                    {
                                        cc.Item().Row(hr =>
                                        {
                                            hr.RelativeItem().Text(chart.Title).FontSize(9).Bold().FontColor(Colors.Grey.Darken4);
                                            if (!string.IsNullOrWhiteSpace(chart.Subtitle))
                                                hr.AutoItem().Text(chart.Subtitle).FontSize(7).FontColor(Colors.Grey.Darken1);
                                        });
                                        cc.Item().PaddingTop(6).Height(130).Element(box =>
                                        {
                                            if (chart.Items.Count == 0)
                                            {
                                                box.Background(Colors.Grey.Lighten5).Border(0.5f).BorderColor(Colors.Grey.Lighten2)
                                                    .AlignCenter().AlignMiddle()
                                                    .Text(chart.EmptyText).FontSize(8).Italic().FontColor(Colors.Grey.Medium);
                                            }
                                            else
                                            {
                                                var svg = chart.IsLineChart
                                                    ? BuildLineChartSvg(chart.Items)
                                                    : BuildBarChartSvg(chart.Items);
                                                box.Svg(svg);
                                            }
                                        });
                                    });
                                }
                                if (chartPair.Length == 1)
                                    cr.RelativeItem();
                            });
                        }
                    }

                    // Detailed Table Sections
                    foreach (var section in m.Sections)
                    {
                        col.Item().ShowEntire().Column(sc =>
                        {
                            sc.Spacing(4);
                            sc.Item().Text(section.Title.ToUpperInvariant()).FontSize(8.5f).Bold().FontColor(Colors.Teal.Darken3);
                            if (section.Rows.Count == 0)
                            {
                                sc.Item().Border(0.75f).BorderColor(Colors.Grey.Lighten2).Background(Colors.Grey.Lighten5)
                                    .PaddingHorizontal(10).PaddingVertical(10)
                                    .Text(section.EmptyText).FontSize(8).Italic().FontColor(Colors.Grey.Darken1);
                            }
                            else
                            {
                                sc.Item().Border(0.75f).BorderColor(Colors.Grey.Lighten2).Column(tbl =>
                                {
                                    tbl.Item().Background(Colors.Teal.Darken3).PaddingHorizontal(8).PaddingVertical(6).Row(hr =>
                                    {
                                        for (var i = 0; i < section.Headers.Count; i++)
                                        {
                                            var weight = section.ColumnWeights is not null && i < section.ColumnWeights.Count ? section.ColumnWeights[i] : 1f;
                                            var right = section.RightAlignColumns is not null && i < section.RightAlignColumns.Count && section.RightAlignColumns[i];
                                            var hdr = section.Headers[i];
                                            hr.RelativeItem(weight).Text(t =>
                                            {
                                                if (right) t.AlignRight();
                                                t.Span(hdr).FontSize(7.5f).Bold().FontColor(Colors.White);
                                            });
                                        }
                                    });

                                    for (var rIdx = 0; rIdx < section.Rows.Count; rIdx++)
                                    {
                                        var row = section.Rows[rIdx];
                                        var bg = rIdx % 2 == 1 ? Colors.Grey.Lighten5 : Colors.White;
                                        tbl.Item().Background(bg).BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingHorizontal(8).PaddingVertical(5).Row(rr =>
                                        {
                                            for (var i = 0; i < section.Headers.Count; i++)
                                            {
                                                var weight = section.ColumnWeights is not null && i < section.ColumnWeights.Count ? section.ColumnWeights[i] : 1f;
                                                var right = section.RightAlignColumns is not null && i < section.RightAlignColumns.Count && section.RightAlignColumns[i];
                                                var cell = i < row.Count ? row[i] : "";
                                                rr.RelativeItem(weight).Text(t =>
                                                {
                                                    if (right) t.AlignRight();
                                                    t.Span(cell).FontSize(7.5f).FontColor(Colors.Grey.Darken4);
                                                });
                                            }
                                        });
                                    }
                                });
                            }

                            if (!string.IsNullOrWhiteSpace(section.FooterNote))
                                sc.Item().PaddingTop(1).Text(section.FooterNote).FontSize(7).FontColor(Colors.Grey.Darken1);
                        });
                    }
                });

                page.Footer().Column(fc =>
                {
                    fc.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten2);
                    fc.Item().PaddingTop(4).Row(r =>
                    {
                        r.RelativeItem().Text($"Generated: {m.GeneratedAtLocal}  •  MedLedger Analytics").FontSize(7).FontColor(Colors.Grey.Darken1);
                        r.ConstantItem(100).Text(t =>
                        {
                            t.AlignRight();
                            t.DefaultTextStyle(x => x.FontSize(7).FontColor(Colors.Grey.Darken1));
                            t.Span("Page ");
                            t.CurrentPageNumber();
                            t.Span(" of ");
                            t.TotalPages();
                        });
                    });
                });
            });
        }).GeneratePdf();
    }

    private static string XmlEsc(string s) => System.Security.SecurityElement.Escape(s) ?? "";

    private static string BuildBarChartSvg(IReadOnlyList<AnalyticsPdfBarItem> items)
    {
        const double w = 360, h = 160;
        const double padL = 16, padR = 16, padT = 22, padB = 28;
        var plotW = w - padL - padR;
        var plotH = h - padT - padB;
        var baseLine = padT + plotH;

        var maxAbs = items.Max(x => Math.Abs(x.Value));
        if (maxAbs <= 0m) maxAbs = 1m;
        var yMax = (double)maxAbs * 1.15;

        var sb = new System.Text.StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {w} {h}\" width=\"{w}\" height=\"{h}\">");
        for (var i = 0; i <= 3; i++)
        {
            var gy = padT + plotH * (1.0 - i / 3.0);
            sb.Append($"<line x1=\"{padL:0.#}\" y1=\"{gy:0.#}\" x2=\"{w - padR:0.#}\" y2=\"{gy:0.#}\" stroke=\"#E2E8F0\" stroke-width=\"1\"/>");
        }

        var slotW = plotW / items.Count;
        var barW = Math.Clamp(slotW * 0.56, 14, 42);
        for (var i = 0; i < items.Count; i++)
        {
            var it = items[i];
            var mag = (double)Math.Abs(it.Value);
            var bh = mag > 0 ? Math.Max(4, plotH * (mag / yMax)) : 0;
            var bx = padL + i * slotW + (slotW - barW) / 2.0;
            var by = baseLine - bh;
            var cx = bx + barW / 2.0;
            var color = string.IsNullOrWhiteSpace(it.ColorHex) ? "#0284C7" : it.ColorHex;

            if (bh > 0)
                sb.Append($"<rect x=\"{bx:0.#}\" y=\"{by:0.#}\" width=\"{barW:0.#}\" height=\"{bh:0.#}\" rx=\"3\" fill=\"{XmlEsc(color)}\"/>");

            var valY = Math.Max(11, by - 4);
            sb.Append($"<text x=\"{cx:0.#}\" y=\"{valY:0.#}\" text-anchor=\"middle\" font-family=\"sans-serif\" font-size=\"8.5\" font-weight=\"bold\" fill=\"#0F172A\">{XmlEsc(it.ValueText)}</text>");
            sb.Append($"<text x=\"{cx:0.#}\" y=\"{baseLine + 14:0.#}\" text-anchor=\"middle\" font-family=\"sans-serif\" font-size=\"8\" fill=\"#64748B\">{XmlEsc(it.Label)}</text>");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    private static string BuildLineChartSvg(IReadOnlyList<AnalyticsPdfBarItem> items)
    {
        const double w = 360, h = 160;
        const double padL = 18, padR = 18, padT = 20, padB = 28;
        var plotW = w - padL - padR;
        var plotH = h - padT - padB;
        var baseLine = padT + plotH;

        var maxVal = items.Max(x => Math.Max(0m, x.Value));
        if (maxVal <= 0m) maxVal = 1m;
        var yMax = (double)maxVal * 1.15;

        var sb = new System.Text.StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {w} {h}\" width=\"{w}\" height=\"{h}\">");
        for (var i = 0; i <= 3; i++)
        {
            var gy = padT + plotH * (1.0 - i / 3.0);
            sb.Append($"<line x1=\"{padL:0.#}\" y1=\"{gy:0.#}\" x2=\"{w - padR:0.#}\" y2=\"{gy:0.#}\" stroke=\"#E2E8F0\" stroke-width=\"1\"/>");
        }

        var pts = new (double X, double Y)[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var x = items.Count == 1 ? padL + plotW / 2.0 : padL + plotW * i / (items.Count - 1);
            var y = padT + plotH * (1.0 - ((double)Math.Max(0m, items[i].Value) / yMax));
            pts[i] = (x, y);
        }

        var color = items[0].ColorHex;
        if (pts.Length >= 2)
        {
            var area = new System.Text.StringBuilder();
            area.Append($"M {pts[0].X:0.#} {baseLine:0.#} ");
            foreach (var p in pts) area.Append($"L {p.X:0.#} {p.Y:0.#} ");
            area.Append($"L {pts[^1].X:0.#} {baseLine:0.#} Z");
            sb.Append($"<path d=\"{area}\" fill=\"{XmlEsc(color)}\" fill-opacity=\"0.14\"/>");

            var line = string.Join(" ", pts.Select((p, idx) => $"{(idx == 0 ? "M" : "L")} {p.X:0.#} {p.Y:0.#}"));
            sb.Append($"<path d=\"{line}\" fill=\"none\" stroke=\"{XmlEsc(color)}\" stroke-width=\"2\"/>");
        }

        var step = Math.Max(1, (int)Math.Ceiling(items.Count / 6.0));
        for (var i = 0; i < pts.Length; i++)
        {
            sb.Append($"<circle cx=\"{pts[i].X:0.#}\" cy=\"{pts[i].Y:0.#}\" r=\"3\" fill=\"#FFFFFF\" stroke=\"{XmlEsc(color)}\" stroke-width=\"1.8\"/>");
            if (i % step == 0 || i == pts.Length - 1)
                sb.Append($"<text x=\"{pts[i].X:0.#}\" y=\"{baseLine + 14:0.#}\" text-anchor=\"middle\" font-family=\"sans-serif\" font-size=\"8\" fill=\"#64748B\">{XmlEsc(items[i].Label)}</text>");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    public byte[] GeneratePatientHistoryPdf(PatientHistoryPdfModel m)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(30);
                page.DefaultTextStyle(x => x.FontSize(9).FontColor(Colors.Grey.Darken4));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        if (!string.IsNullOrWhiteSpace(m.ClinicLogoAbsPath) && File.Exists(m.ClinicLogoAbsPath))
                            row.ConstantItem(46).Height(46).Image(m.ClinicLogoAbsPath).FitArea();
                        row.RelativeItem().PaddingLeft(8).Column(c =>
                        {
                            c.Item().Text(m.ClinicName).FontSize(14).Bold().FontColor(Colors.Teal.Darken3);
                            if (!string.IsNullOrWhiteSpace(m.ClinicAddress)) c.Item().Text(m.ClinicAddress).FontSize(8);
                            if (!string.IsNullOrWhiteSpace(m.ClinicPhone)) c.Item().Text($"Phone: {m.ClinicPhone}").FontSize(8);
                            if (!string.IsNullOrWhiteSpace(m.ClinicRegNo)) c.Item().Text($"Reg: {m.ClinicRegNo}").FontSize(8);
                        });
                        row.ConstantItem(200).AlignRight().Column(c =>
                        {
                            c.Item().Text("COMPLETE PATIENT HISTORY").FontSize(11).Bold().FontColor(Colors.Teal.Darken3);
                            c.Item().Text(m.DoctorName).FontSize(9).SemiBold();
                            if (!string.IsNullOrWhiteSpace(m.DoctorQualification)) c.Item().Text(m.DoctorQualification).FontSize(8);
                        });
                    });
                    col.Item().PaddingVertical(6).LineHorizontal(1).LineColor(Colors.Teal.Lighten2);
                });

                page.Content().Column(col =>
                {
                    col.Spacing(10);

                    // Patient Demographics Summary
                    col.Item().Background(Colors.Grey.Lighten4).Padding(10).Column(c =>
                    {
                        c.Spacing(3);
                        c.Item().Text($"{m.PatientName} ({m.PatientCode})").FontSize(12).Bold();
                        c.Item().Text(m.DemographicsLine).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                        c.Item().Text($"Phone: {m.PhoneLine}   |   Address: {m.AddressLine}").FontSize(8.5f);
                        if (!string.IsNullOrWhiteSpace(m.EmergencyContactLine))
                            c.Item().Text($"Emergency Contact: {m.EmergencyContactLine}").FontSize(8.5f);
                    });

                    // Medical Profile
                    col.Item().Row(r =>
                    {
                        r.Spacing(8);
                        r.RelativeItem().Border(0.5f).BorderColor(Colors.Red.Lighten2).Background(Colors.Red.Lighten5).Padding(7).Column(c =>
                        {
                            c.Item().Text("ALLERGIES").FontSize(7.5f).Bold().FontColor(Colors.Red.Darken3);
                            c.Item().Text(m.Allergies).FontSize(8.5f);
                        });
                        r.RelativeItem().Border(0.5f).BorderColor(Colors.Orange.Lighten2).Background(Colors.Orange.Lighten5).Padding(7).Column(c =>
                        {
                            c.Item().Text("CHRONIC CONDITIONS").FontSize(7.5f).Bold().FontColor(Colors.Orange.Darken3);
                            c.Item().Text(m.ChronicConditions).FontSize(8.5f);
                        });
                    });

                    if (!string.IsNullOrWhiteSpace(m.MedicalNotes))
                        col.Item().Text(t => { t.DefaultTextStyle(x => x.FontSize(8.5f)); t.Span("Medical Notes: ").Bold(); t.Span(m.MedicalNotes); });

                    col.Item().PaddingTop(4).Text($"VISIT HISTORY ({m.Visits.Count} finalized visit(s))").FontSize(10).Bold().FontColor(Colors.Teal.Darken3);

                    if (m.Visits.Count == 0)
                    {
                        col.Item().Text("No finalized consultations recorded yet.").FontSize(9).Italic().FontColor(Colors.Grey.Darken1);
                    }
                    else
                    {
                        var visitNo = 1;
                        foreach (var v in m.Visits)
                        {
                            col.Item().Border(0.75f).BorderColor(Colors.Grey.Lighten1).Padding(9).Column(vc =>
                            {
                                vc.Spacing(4);
                                vc.Item().Row(hr =>
                                {
                                    hr.RelativeItem().Text($"#{visitNo++}  {v.VisitDateLocal}  —  {v.Diagnosis}").FontSize(10).Bold().FontColor(Colors.Teal.Darken4);
                                    hr.ConstantItem(170).AlignRight().Text(v.BillingSummary).FontSize(8).SemiBold().FontColor(Colors.Grey.Darken2);
                                });
                                vc.Item().Text(t => { t.Span("Reason for visit: ").Bold(); t.Span(v.ChiefComplaint); });
                                if (v.VitalsSummary != "—")
                                    vc.Item().Text(t => { t.DefaultTextStyle(x => x.FontSize(8.5f)); t.Span("Vitals: ").Bold(); t.Span(v.VitalsSummary); });
                                if (v.ClinicalNotes != "—")
                                    vc.Item().Text(t => { t.DefaultTextStyle(x => x.FontSize(8.5f)); t.Span("Notes / Treatments: ").Bold(); t.Span(v.ClinicalNotes); });
                                if (v.FollowUpDate != "—")
                                    vc.Item().Text(t => { t.DefaultTextStyle(x => x.FontSize(8.5f)); t.Span("Follow-up Date: ").Bold(); t.Span(v.FollowUpDate); });

                                RenderRxSection(vc, "MEDICINES DISPENSED AT CLINIC", v.InClinicItems);
                                RenderRxSection(vc, "MEDICINES TO BUY AT PHARMACY", v.ExternalItems);

                                if (v.Addendums.Count > 0)
                                {
                                    vc.Item().PaddingTop(3).Column(ac =>
                                    {
                                        ac.Item().Text("ADDENDUMS").FontSize(8).Bold().FontColor(Colors.Orange.Darken3);
                                        foreach (var a in v.Addendums)
                                            ac.Item().Text($"[{a.CreatedAtLocal}] {a.AuthorName}: {a.NoteText}").FontSize(7.5f);
                                    });
                                }
                            });
                        }
                    }
                });

                page.Footer().Row(r =>
                {
                    r.RelativeItem().Text($"Generated: {m.GeneratedAtLocal} • MedLedger").FontSize(7).FontColor(Colors.Grey.Darken1);
                    r.ConstantItem(100).AlignRight().Text(t =>
                    {
                        t.DefaultTextStyle(x => x.FontSize(7).FontColor(Colors.Grey.Darken1));
                        t.Span("Page ");
                        t.CurrentPageNumber();
                        t.Span(" of ");
                        t.TotalPages();
                    });
                });
            });
        }).GeneratePdf();
    }

    public byte[] GenerateInvoicePdf(InvoicePdfModel m)
        => BuildInvoiceDocument(m).GeneratePdf();

    public IReadOnlyList<byte[]> RenderInvoicePreviewPages(InvoicePdfModel m)
        => BuildInvoiceDocument(m).GenerateImages(PreviewImageSettings).ToList();

    private static Document BuildInvoiceDocument(InvoicePdfModel m)
    {
        var pageSize = string.Equals(m.PaperSize, "A5", StringComparison.OrdinalIgnoreCase)
            ? PageSizes.A5 : PageSizes.A4;
        var isA5 = string.Equals(m.PaperSize, "A5", StringComparison.OrdinalIgnoreCase);

        var statusBg = m.PaymentStatus.ToUpperInvariant() switch
        {
            "PAID" => Colors.Green.Lighten4,
            "UNPAID" => Colors.Orange.Lighten4,
            _ => Colors.Grey.Lighten3
        };
        var statusFg = m.PaymentStatus.ToUpperInvariant() switch
        {
            "PAID" => Colors.Green.Darken3,
            "UNPAID" => Colors.Orange.Darken3,
            _ => Colors.Grey.Darken2
        };

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(pageSize);
                page.Margin(isA5 ? 24 : 32);
                page.DefaultTextStyle(x => x.FontSize(isA5 ? 8.5f : 9.5f).FontColor(Colors.Grey.Darken4));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        if (!string.IsNullOrWhiteSpace(m.ClinicLogoAbsPath) && File.Exists(m.ClinicLogoAbsPath))
                        {
                            row.ConstantItem(isA5 ? 40 : 50).Height(isA5 ? 40 : 50).Image(m.ClinicLogoAbsPath).FitArea();
                            row.ConstantItem(12);
                        }
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text(m.ClinicName).FontSize(isA5 ? 14 : 18).Bold().FontColor(Colors.Teal.Darken3);
                            var sub = string.Join("  •  ", new[] { m.ClinicAddress, m.ClinicPhone, string.IsNullOrWhiteSpace(m.ClinicRegNo) ? null : $"Reg #{m.ClinicRegNo}" }.Where(s => !string.IsNullOrWhiteSpace(s)));
                            if (!string.IsNullOrWhiteSpace(sub))
                                c.Item().PaddingTop(1).Text(sub).FontSize(isA5 ? 7.5f : 8.5f).FontColor(Colors.Grey.Darken1);
                            var docLine = string.Join("  •  ", new[] { m.DoctorName, m.DoctorQualification, string.IsNullOrWhiteSpace(m.DoctorRegNo) ? null : $"Reg #{m.DoctorRegNo}" }.Where(s => !string.IsNullOrWhiteSpace(s)));
                            if (!string.IsNullOrWhiteSpace(docLine))
                                c.Item().PaddingTop(2).Text(docLine).FontSize(isA5 ? 8 : 9).SemiBold().FontColor(Colors.Grey.Darken3);
                        });
                        row.ConstantItem(isA5 ? 125 : 155).Column(c =>
                        {
                            c.Item().Text(t =>
                            {
                                t.AlignRight();
                                t.Span("INVOICE").FontSize(isA5 ? 14 : 18).Bold().FontColor(Colors.Teal.Darken4);
                            });
                            c.Item().PaddingTop(2).Text(t =>
                            {
                                t.AlignRight();
                                t.Span($"No: {m.InvoiceNumber}").FontSize(8).SemiBold().FontColor(Colors.Grey.Darken3);
                            });
                            c.Item().Text(t =>
                            {
                                t.AlignRight();
                                t.Span($"Date: {m.VisitDateLocal}").FontSize(8).FontColor(Colors.Grey.Darken1);
                            });
                            c.Item().PaddingTop(4).Row(sr =>
                            {
                                sr.RelativeItem();
                                sr.AutoItem().Background(statusBg).PaddingHorizontal(9).PaddingVertical(2)
                                    .Text(m.PaymentStatus.ToUpperInvariant()).FontSize(7.5f).Bold().FontColor(statusFg);
                            });
                        });
                    });
                    col.Item().PaddingTop(10).PaddingBottom(12).LineHorizontal(1.5f).LineColor(Colors.Teal.Darken2);
                });

                page.Content().Column(col =>
                {
                    col.Spacing(14);

                    // Patient & Payment Summary Card
                    col.Item().Border(0.75f).BorderColor(Colors.Grey.Lighten2).Background(Colors.Grey.Lighten5).Padding(12).Row(r =>
                    {
                        r.RelativeItem(1.4f).Column(c =>
                        {
                            c.Spacing(2);
                            c.Item().Text("BILL TO").FontSize(7.5f).Bold().FontColor(Colors.Teal.Darken3);
                            c.Item().Text(m.PatientName).FontSize(isA5 ? 10 : 11.5f).Bold().FontColor(Colors.Grey.Darken4);
                            var meta = string.Join("  •  ", new[] { m.PatientCode, m.PatientPhone }.Where(s => !string.IsNullOrWhiteSpace(s)));
                            if (!string.IsNullOrWhiteSpace(meta))
                                c.Item().Text(meta).FontSize(8.5f).FontColor(Colors.Grey.Darken2);
                        });
                        r.ConstantItem(16);
                        r.RelativeItem(1f).Column(c =>
                        {
                            c.Spacing(2);
                            c.Item().Text("PAYMENT DETAILS").FontSize(7.5f).Bold().FontColor(Colors.Teal.Darken3);
                            c.Item().Text(t =>
                            {
                                t.DefaultTextStyle(x => x.FontSize(8.5f));
                                t.Span("Status: ").FontColor(Colors.Grey.Darken1);
                                t.Span(m.PaymentStatus).Bold().FontColor(statusFg);
                            });
                            if (!string.IsNullOrWhiteSpace(m.PaymentMode))
                            {
                                c.Item().Text(t =>
                                {
                                    t.DefaultTextStyle(x => x.FontSize(8.5f));
                                    t.Span("Method: ").FontColor(Colors.Grey.Darken1);
                                    t.Span(m.PaymentMode).SemiBold();
                                });
                            }
                            if (!string.IsNullOrWhiteSpace(m.PaidAtLocal))
                            {
                                c.Item().Text(t =>
                                {
                                    t.DefaultTextStyle(x => x.FontSize(8));
                                    t.Span("Paid on: ").FontColor(Colors.Grey.Darken1);
                                    t.Span(m.PaidAtLocal).FontColor(Colors.Grey.Darken2);
                                });
                            }
                        });
                    });

                    // Itemized Line Table (using Text.AlignRight inside Row/Table to avoid QuestPDF container AlignRight offset bug)
                    col.Item().Border(0.75f).BorderColor(Colors.Grey.Lighten2).Column(tbl =>
                    {
                        tbl.Item().Background(Colors.Teal.Darken3).PaddingVertical(8).PaddingHorizontal(10).Row(h =>
                        {
                            h.ConstantItem(24).Text("#").FontSize(8.5f).Bold().FontColor(Colors.White);
                            h.RelativeItem(3.4f).Text("Description").FontSize(8.5f).Bold().FontColor(Colors.White);
                            h.RelativeItem(1.2f).Text(t => { t.AlignRight(); t.Span("Qty").FontSize(8.5f).Bold().FontColor(Colors.White); });
                            h.RelativeItem(1.3f).Text(t => { t.AlignRight(); t.Span("Rate").FontSize(8.5f).Bold().FontColor(Colors.White); });
                            h.RelativeItem(1.5f).Text(t => { t.AlignRight(); t.Span($"Amount ({m.CurrencyCode})").FontSize(8.5f).Bold().FontColor(Colors.White); });
                        });

                        var idx = 0;
                        foreach (var line in m.Lines)
                        {
                            var rowNum = idx + 1;
                            var bg = idx++ % 2 == 1 ? Colors.Grey.Lighten5 : Colors.White;
                            tbl.Item().Background(bg).BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(8).PaddingHorizontal(10).Row(r =>
                            {
                                r.ConstantItem(24).Text($"{rowNum}").FontSize(8.5f).FontColor(Colors.Grey.Darken1);
                                r.RelativeItem(3.4f).Text(line.Description).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken4);
                                r.RelativeItem(1.2f).Text(t => { t.AlignRight(); t.Span(line.Quantity).FontSize(8.5f).FontColor(Colors.Grey.Darken2); });
                                r.RelativeItem(1.3f).Text(t => { t.AlignRight(); t.Span(line.UnitPrice).FontSize(8.5f).FontColor(Colors.Grey.Darken2); });
                                r.RelativeItem(1.5f).Text(t => { t.AlignRight(); t.Span(line.Amount).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken4); });
                            });
                        }
                    });

                    // Totals Box
                    col.Item().Row(outer =>
                    {
                        outer.RelativeItem();
                        outer.ConstantItem(isA5 ? 195 : 230).Border(0.75f).BorderColor(Colors.Grey.Lighten2).Column(totals =>
                        {
                            totals.Item().PaddingHorizontal(12).PaddingTop(9).PaddingBottom(5).Row(r =>
                            {
                                r.RelativeItem().Text("Subtotal").FontSize(9).FontColor(Colors.Grey.Darken2);
                                r.ConstantItem(95).Text(t => { t.AlignRight(); t.Span(m.SubtotalText).FontSize(9).SemiBold(); });
                            });
                            totals.Item().PaddingHorizontal(12).PaddingBottom(9).Row(r =>
                            {
                                r.RelativeItem().Text("Discount").FontSize(9).FontColor(Colors.Grey.Darken2);
                                r.ConstantItem(95).Text(t => { t.AlignRight(); t.Span($"- {m.DiscountText}").FontSize(9).FontColor(Colors.Grey.Darken2); });
                            });
                            totals.Item().Background(Colors.Teal.Lighten5).BorderTop(1).BorderColor(Colors.Teal.Lighten2).PaddingHorizontal(12).PaddingVertical(9).Row(r =>
                            {
                                r.RelativeItem().Text(m.PaymentStatus == "PAID" ? "Total Paid" : "Total Due")
                                    .FontSize(10.5f).Bold().FontColor(Colors.Teal.Darken4);
                                r.ConstantItem(100).Text(t =>
                                {
                                    t.AlignRight();
                                    t.Span(m.TotalText).FontSize(11).Bold().FontColor(Colors.Teal.Darken4);
                                });
                            });
                        });
                    });

                    // Signature & Note
                    col.Item().PaddingTop(28).Row(r =>
                    {
                        r.RelativeItem().AlignBottom().Column(nc =>
                        {
                            nc.Item().Text("Notes").FontSize(8).Bold().FontColor(Colors.Grey.Darken2);
                            nc.Item().Text($"Thank you for visiting {m.ClinicName}. Please keep this invoice for your records.")
                                .FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                        });
                        r.ConstantItem(170).Column(sc =>
                        {
                            sc.Item().PaddingTop(14).LineHorizontal(0.75f).LineColor(Colors.Grey.Darken1);
                            sc.Item().PaddingTop(4).Text(t =>
                            {
                                t.AlignCenter();
                                t.Span(m.DoctorName).FontSize(8.5f).SemiBold().FontColor(Colors.Grey.Darken3);
                            });
                            sc.Item().Text(t =>
                            {
                                t.AlignCenter();
                                t.Span("Authorized Signatory").FontSize(7.5f).FontColor(Colors.Grey.Darken1);
                            });
                        });
                    });
                });

                page.Footer().Column(fc =>
                {
                    fc.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten2);
                    fc.Item().PaddingTop(4).Row(r =>
                    {
                        r.RelativeItem().Text($"Generated: {m.GeneratedAtLocal}  •  Computer-generated invoice").FontSize(7).FontColor(Colors.Grey.Darken1);
                        r.ConstantItem(100).Text(t =>
                        {
                            t.AlignRight();
                            t.Span("MedLedger").FontSize(7).SemiBold().FontColor(Colors.Teal.Darken3);
                        });
                    });
                });
            });
        });
    }
}
