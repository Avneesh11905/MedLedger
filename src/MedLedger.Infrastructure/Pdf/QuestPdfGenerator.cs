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
        var isA5 = string.Equals(m.PaperSize, "A5", StringComparison.OrdinalIgnoreCase);
        var pageSize = isA5 ? PageSizes.A5 : PageSizes.A4;

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(pageSize);
                page.Margin(isA5 ? 24 : 30);
                page.DefaultTextStyle(x => x.FontSize(isA5 ? 8.5f : 9.2f).FontColor(Colors.Grey.Darken4));

                page.Header().Column(col =>
                {
                    col.Item().Row(row =>
                    {
                        if (!string.IsNullOrWhiteSpace(m.ClinicLogoAbsPath) && File.Exists(m.ClinicLogoAbsPath))
                        {
                            row.ConstantItem(isA5 ? 40 : 48).Height(isA5 ? 40 : 48).AlignMiddle().Image(m.ClinicLogoAbsPath).FitArea();
                            row.ConstantItem(12);
                        }
                        row.RelativeItem().AlignMiddle().Column(c =>
                        {
                            c.Item().Text(m.ClinicName).FontSize(isA5 ? 14 : 17).Bold().FontColor(Colors.Teal.Darken3);
                            var sub = string.Join("  •  ", new[] { m.ClinicAddress, m.ClinicPhone, string.IsNullOrWhiteSpace(m.ClinicRegNo) ? null : $"Reg #{m.ClinicRegNo}" }.Where(s => !string.IsNullOrWhiteSpace(s)));
                            if (!string.IsNullOrWhiteSpace(sub))
                                c.Item().PaddingTop(1).Text(sub).FontSize(isA5 ? 7.5f : 8).FontColor(Colors.Grey.Darken1);
                            var docLine = string.Join("  •  ", new[] { m.DoctorName, m.DoctorQualification, string.IsNullOrWhiteSpace(m.DoctorRegNo) ? null : $"Reg #{m.DoctorRegNo}", m.DoctorPhone }.Where(s => !string.IsNullOrWhiteSpace(s)));
                            c.Item().PaddingTop(2).Text(docLine).FontSize(isA5 ? 8 : 8.8f).SemiBold().FontColor("#0F172A");
                        });
                        row.ConstantItem(isA5 ? 125 : 155).AlignMiddle().Column(c =>
                        {
                            c.Item().Text(t =>
                            {
                                t.AlignRight();
                                t.Span("CLINICAL SUMMARY").FontSize(isA5 ? 9.5f : 11).Bold().FontColor(Colors.Teal.Darken4);
                            });
                            c.Item().PaddingTop(2).Text(t => { t.AlignRight(); t.Span($"Report: {m.ReportCode}").FontSize(7.5f).SemiBold().FontColor("#334155"); });
                            c.Item().Text(t => { t.AlignRight(); t.Span($"Date: {m.VisitDateLocal}").FontSize(7.5f).FontColor("#64748B"); });
                        });
                    });
                    col.Item().PaddingTop(8).PaddingBottom(10).LineHorizontal(1.5f).LineColor(Colors.Teal.Darken2);
                });

                page.Content().Column(col =>
                {
                    col.Spacing(11);

                    // Patient Info Bar (using Text.AlignRight to prevent QuestPDF offset bug)
                    col.Item().Border(0.75f).BorderColor("#CBD5E1").Background("#F8FAFC").PaddingHorizontal(12).PaddingVertical(9).Row(r =>
                    {
                        r.RelativeItem(1.6f).Column(c =>
                        {
                            c.Item().Text("PATIENT").FontSize(6.5f).Bold().FontColor(Colors.Teal.Darken3);
                            c.Item().Text(m.PatientName).FontSize(isA5 ? 10 : 11.5f).Bold().FontColor("#0F172A");
                            c.Item().Text($"Patient ID: {m.PatientCode}").FontSize(7.5f).FontColor("#64748B");
                        });
                        r.ConstantItem(12);
                        r.RelativeItem(1f).AlignMiddle().Column(c =>
                        {
                            c.Item().Text(t => { t.AlignRight(); t.Span("AGE / SEX").FontSize(6.5f).Bold().FontColor(Colors.Teal.Darken3); });
                            c.Item().Text(t => { t.AlignRight(); t.Span(m.AgeSexText).FontSize(isA5 ? 9 : 10).SemiBold().FontColor("#0F172A"); });
                            c.Item().Text(t => { t.AlignRight(); t.Span($"Visited: {m.VisitDateLocal}").FontSize(7.5f).FontColor("#64748B"); });
                        });
                    });

                    // Vitals Strip (when recorded)
                    if (!string.IsNullOrWhiteSpace(m.VitalsSummary))
                    {
                        col.Item().Border(0.5f).BorderColor("#E2E8F0").Background("#FFFFFF").PaddingHorizontal(10).PaddingVertical(6).Row(vr =>
                        {
                            vr.AutoItem().PaddingRight(8).AlignMiddle().Text("VITALS").FontSize(7).Bold().FontColor(Colors.Teal.Darken3);
                            vr.RelativeItem().AlignMiddle().Text(m.VitalsSummary).FontSize(8.2f).SemiBold().FontColor("#334155");
                        });
                    }

                    // Clinical Assessment (Chief Complaint + Diagnosis)
                    col.Item().Border(0.75f).BorderColor("#E2E8F0").PaddingHorizontal(12).PaddingVertical(10).Row(ar =>
                    {
                        ar.RelativeItem(1f).PaddingRight(12).Column(c =>
                        {
                            c.Item().Text("CHIEF COMPLAINT").FontSize(7).Bold().FontColor("#64748B");
                            c.Item().PaddingTop(2).Text(string.IsNullOrWhiteSpace(m.ChiefComplaint) ? "—" : m.ChiefComplaint)
                                .FontSize(isA5 ? 8.5f : 9.2f).FontColor("#0F172A");
                        });
                        ar.RelativeItem(1.2f).BorderLeft(0.75f).BorderColor("#E2E8F0").PaddingLeft(12).Column(c =>
                        {
                            c.Item().Text("DIAGNOSIS").FontSize(7).Bold().FontColor(Colors.Teal.Darken3);
                            c.Item().PaddingTop(2).Text(string.IsNullOrWhiteSpace(m.DiagnosisSummary) ? "—" : m.DiagnosisSummary)
                                .FontSize(isA5 ? 9.5f : 10.5f).Bold().FontColor("#0F172A");
                        });
                    });

                    // Treatments / Procedures Performed (clinical names only — NO prices!)
                    if (m.Treatments is { Count: > 0 })
                    {
                        col.Item().Border(0.5f).BorderColor("#99F6E4").Background("#F0FDFA").PaddingHorizontal(12).PaddingVertical(8).Column(c =>
                        {
                            c.Item().Text("TREATMENTS / PROCEDURES").FontSize(7).Bold().FontColor(Colors.Teal.Darken3);
                            c.Item().PaddingTop(2).Text(string.Join("   •   ", m.Treatments))
                                .FontSize(isA5 ? 8.5f : 9.2f).SemiBold().FontColor("#134E4A");
                        });
                    }

                    // Unified Prescription Table (Rx) — no confusing split into clinic vs external
                    var rxList = m.AllPrescriptions is { Count: > 0 }
                        ? m.AllPrescriptions
                        : m.InClinicItems.Concat(m.ExternalItems).ToList();
                    if (rxList.Count > 0)
                    {
                        col.Item().Column(rx =>
                        {
                            rx.Spacing(3);
                            rx.Item().Row(rr =>
                            {
                                rr.AutoItem().PaddingRight(6).Text("Rx").FontSize(13).Bold().Italic().FontColor(Colors.Teal.Darken3);
                                rr.RelativeItem().AlignMiddle().Text("PRESCRIPTION").FontSize(8.5f).Bold().FontColor("#0F172A");
                            });
                            RenderRxSection(rx, null, rxList);
                        });
                    }

                    // Doctor's Advice & Notes
                    if (!string.IsNullOrWhiteSpace(m.ClinicalNotes))
                    {
                        col.Item().Border(0.5f).BorderColor("#E2E8F0").Background("#F8FAFC").PaddingHorizontal(12).PaddingVertical(8).Column(c =>
                        {
                            c.Item().Text("ADVICE & CLINICAL NOTES").FontSize(7).Bold().FontColor("#475569");
                            c.Item().PaddingTop(2).Text(m.ClinicalNotes).FontSize(isA5 ? 8.2f : 8.8f).FontColor("#334155");
                        });
                    }

                    // Follow-Up Callout
                    if (!string.IsNullOrWhiteSpace(m.FollowUpDate))
                    {
                        col.Item().Border(0.5f).BorderColor("#FDE68A").Background("#FFFBEB").PaddingHorizontal(12).PaddingVertical(7).Row(fr =>
                        {
                            fr.AutoItem().PaddingRight(8).AlignMiddle().Text("NEXT FOLLOW-UP").FontSize(7).Bold().FontColor("#B45309");
                            fr.RelativeItem().AlignMiddle().Text(m.FollowUpDate).FontSize(isA5 ? 8.5f : 9.2f).Bold().FontColor("#78350F");
                        });
                    }

                    // Post-visit Addendums
                    if (m.Addendums.Count > 0)
                    {
                        col.Item().Border(0.5f).BorderColor("#FDE68A").Background("#FFFBEB").PaddingHorizontal(12).PaddingVertical(8).Column(c =>
                        {
                            c.Spacing(2);
                            c.Item().Text("FOLLOW-UP NOTES (ADDENDUMS)").FontSize(7).Bold().FontColor("#B45309");
                            foreach (var a in m.Addendums)
                                c.Item().Text($"[{a.CreatedAtLocal}] {a.AuthorName}: {a.NoteText}").FontSize(8).FontColor("#78350F");
                        });
                    }

                    // Clean vector signature block
                    col.Item().PaddingTop(28).Row(sr =>
                    {
                        sr.RelativeItem();
                        sr.ConstantItem(isA5 ? 160 : 190).Column(sc =>
                        {
                            sc.Item().LineHorizontal(0.75f).LineColor("#64748B");
                            sc.Item().PaddingTop(4).Text(t =>
                            {
                                t.AlignCenter();
                                t.Span(m.DoctorName).FontSize(8.8f).SemiBold().FontColor("#0F172A");
                            });
                            var cred = string.Join(" • ", new[] { m.DoctorQualification, string.IsNullOrWhiteSpace(m.DoctorRegNo) ? null : $"Reg #{m.DoctorRegNo}" }.Where(s => !string.IsNullOrWhiteSpace(s)));
                            if (!string.IsNullOrWhiteSpace(cred))
                                sc.Item().Text(t => { t.AlignCenter(); t.Span(cred).FontSize(7).FontColor("#64748B"); });
                            sc.Item().Text(t => { t.AlignCenter(); t.Span("Doctor's Signature").FontSize(7).FontColor("#94A3B8"); });
                        });
                    });
                });

                page.Footer().Column(fc =>
                {
                    fc.Item().LineHorizontal(0.5f).LineColor("#E2E8F0");
                    fc.Item().PaddingTop(4).Row(r =>
                    {
                        r.RelativeItem().Text($"Generated: {m.GeneratedAtLocal}  •  Consult your doctor before altering dosage.").FontSize(6.8f).FontColor("#64748B");
                        r.ConstantItem(90).Text(t => { t.AlignRight(); t.Span("MedLedger").FontSize(6.8f).SemiBold().FontColor(Colors.Teal.Darken3); });
                    });
                });
            });
        });
    }

    private static void RenderRxSection(ColumnDescriptor col, string? title, IReadOnlyList<PdfPrescriptionLine> items)
    {
        if (items.Count == 0) return;
        col.Item().PaddingTop(title is null ? 0 : 4).Column(c =>
        {
            if (!string.IsNullOrWhiteSpace(title))
                c.Item().Text(title).FontSize(7.5f).Bold().FontColor(Colors.Teal.Darken3);
            c.Item().PaddingTop(3).Border(0.5f).BorderColor(Colors.Grey.Lighten2).Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.RelativeColumn(2.4f); // Medicine
                    cols.RelativeColumn(0.95f); // Dosage
                    cols.RelativeColumn(1.4f); // Route
                    cols.RelativeColumn(1.9f); // Freq
                    cols.RelativeColumn(1.0f); // Duration
                    cols.RelativeColumn(1.0f); // Qty
                    cols.RelativeColumn(1.7f); // Instructions
                });
                table.Header(h =>
                {
                    foreach (var lbl in new[] { "Medicine", "Dosage", "Route", "Frequency", "Duration", "Qty", "Instructions" })
                        h.Cell().Background(Colors.Teal.Darken3).PaddingHorizontal(5).PaddingVertical(4)
                            .Text(lbl).FontSize(7.5f).Bold().FontColor(Colors.White);
                });
                var idx = 0;
                foreach (var it in items)
                {
                    var bg = idx++ % 2 == 1 ? Colors.Grey.Lighten5 : Colors.White;
                    table.Cell().Background(bg).BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingHorizontal(5).PaddingVertical(4).Text(it.MedicineName).FontSize(8).SemiBold();
                    table.Cell().Background(bg).BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingHorizontal(5).PaddingVertical(4).Text(it.Dosage).FontSize(8);
                    table.Cell().Background(bg).BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingHorizontal(5).PaddingVertical(4).Text(it.Route).FontSize(8);
                    table.Cell().Background(bg).BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingHorizontal(5).PaddingVertical(4).Text(it.Frequency).FontSize(8);
                    table.Cell().Background(bg).BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingHorizontal(5).PaddingVertical(4).Text(it.Duration).FontSize(8);
                    table.Cell().Background(bg).BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingHorizontal(5).PaddingVertical(4).Text(it.QuantityText).FontSize(8).SemiBold();
                    table.Cell().Background(bg).BorderTop(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingHorizontal(5).PaddingVertical(4).Text(it.Instructions).FontSize(8);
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
                            row.ConstantItem(44).Height(44).AlignMiddle().Image(m.ClinicLogoAbsPath).FitArea();
                            row.ConstantItem(10);
                        }
                        row.RelativeItem().AlignMiddle().Column(c =>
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
                        {
                            row.ConstantItem(44).Height(44).AlignMiddle().Image(m.ClinicLogoAbsPath).FitArea();
                            row.ConstantItem(10);
                        }
                        row.RelativeItem().AlignMiddle().Column(c =>
                        {
                            c.Item().Text(m.ClinicName).FontSize(14).Bold().FontColor(Colors.Teal.Darken3);
                            if (!string.IsNullOrWhiteSpace(m.ClinicAddress)) c.Item().Text(m.ClinicAddress).FontSize(8);
                            if (!string.IsNullOrWhiteSpace(m.ClinicPhone)) c.Item().Text($"Phone: {m.ClinicPhone}").FontSize(8);
                            if (!string.IsNullOrWhiteSpace(m.ClinicRegNo)) c.Item().Text($"Reg: {m.ClinicRegNo}").FontSize(8);
                        });
                        row.ConstantItem(200).AlignMiddle().Column(c =>
                        {
                            c.Item().Text(t =>
                            {
                                t.AlignRight();
                                t.Span("COMPLETE PATIENT HISTORY").FontSize(11).Bold().FontColor(Colors.Teal.Darken3);
                            });
                            c.Item().Text(t =>
                            {
                                t.AlignRight();
                                t.Span(m.DoctorName).FontSize(9).SemiBold();
                            });
                            if (!string.IsNullOrWhiteSpace(m.DoctorQualification))
                            {
                                c.Item().Text(t =>
                                {
                                    t.AlignRight();
                                    t.Span(m.DoctorQualification).FontSize(8);
                                });
                            }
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
                            var isPaid = v.BillingSummary.Contains("PAID", StringComparison.OrdinalIgnoreCase)
                                && !v.BillingSummary.Contains("UNPAID", StringComparison.OrdinalIgnoreCase);
                            var isUnpaid = v.BillingSummary.Contains("UNPAID", StringComparison.OrdinalIgnoreCase);
                            var badgeBg = isPaid ? "#DCFCE7" : isUnpaid ? "#FFEDD5" : "#F1F5F9";
                            var badgeFg = isPaid ? "#166534" : isUnpaid ? "#9A3412" : "#475569";
                            var badgeBorder = isPaid ? "#86EFAC" : isUnpaid ? "#FDBA74" : "#CBD5E1";

                            col.Item().ShowEntire().Border(0.75f).BorderColor("#CBD5E1").Column(card =>
                            {
                                // Top teal accent bar
                                card.Item().Height(2.5f).Background("#0D9488");

                                // Tinted visit header band
                                card.Item().Background("#F8FAFC").BorderBottom(0.5f).BorderColor("#E2E8F0")
                                    .PaddingHorizontal(10).PaddingVertical(7).Row(hr =>
                                    {
                                        hr.AutoItem().PaddingRight(8).AlignMiddle()
                                            .Background("#0F172A").PaddingHorizontal(6).PaddingVertical(2)
                                            .Text($"#{visitNo++}").FontSize(7.5f).Bold().FontColor(Colors.White);

                                        hr.RelativeItem().PaddingRight(10).AlignMiddle().Column(tc =>
                                        {
                                            tc.Item().Text(v.Diagnosis).FontSize(10.5f).Bold().FontColor("#0F172A");
                                            tc.Item().Text(v.VisitDateLocal).FontSize(7.5f).FontColor("#64748B");
                                        });

                                        hr.AutoItem().AlignMiddle()
                                            .Background(badgeBg).Border(0.5f).BorderColor(badgeBorder)
                                            .PaddingHorizontal(8).PaddingVertical(3)
                                            .Text(v.BillingSummary).FontSize(7.5f).Bold().FontColor(badgeFg);
                                    });

                                // Visit body
                                card.Item().Padding(10).Column(vc =>
                                {
                                    vc.Spacing(6);

                                    // Balanced 2-column metadata grid
                                    vc.Item().Row(mr =>
                                    {
                                        mr.Spacing(14);
                                        mr.RelativeItem(1.6f).Column(mc =>
                                        {
                                            mc.Item().Text("REASON FOR VISIT").FontSize(6.5f).Bold().FontColor("#64748B");
                                            mc.Item().Text(v.ChiefComplaint).FontSize(8.5f).FontColor("#0F172A");
                                        });
                                        mr.RelativeItem(1f).Column(mc =>
                                        {
                                            mc.Item().Text("FOLLOW-UP DATE").FontSize(6.5f).Bold().FontColor("#64748B");
                                            mc.Item().Text(v.FollowUpDate).FontSize(8.5f).SemiBold().FontColor("#0F172A");
                                        });
                                    });

                                    if (v.VitalsSummary != "—" || v.ClinicalNotes != "—")
                                    {
                                        vc.Item().Row(mr =>
                                        {
                                            mr.Spacing(14);
                                            if (v.VitalsSummary != "—")
                                            {
                                                mr.RelativeItem(1f).Column(mc =>
                                                {
                                                    mc.Item().Text("VITALS").FontSize(6.5f).Bold().FontColor("#64748B");
                                                    mc.Item().Text(v.VitalsSummary).FontSize(8).FontColor("#334155");
                                                });
                                            }
                                            if (v.ClinicalNotes != "—")
                                            {
                                                mr.RelativeItem(1.6f).Column(mc =>
                                                {
                                                    mc.Item().Text("ADVICE & NOTES").FontSize(6.5f).Bold().FontColor("#64748B");
                                                    mc.Item().Text(v.ClinicalNotes).FontSize(8).FontColor("#334155");
                                                });
                                            }
                                        });
                                    }

                                    // Highlighted Treatments strip
                                    if (!string.IsNullOrWhiteSpace(v.TreatmentsSummary))
                                    {
                                        vc.Item().Background("#F0FDFA").Border(0.5f).BorderColor("#99F6E4")
                                            .PaddingHorizontal(8).PaddingVertical(5).Column(tc =>
                                            {
                                                tc.Item().Text("TREATMENTS").FontSize(6.5f).Bold().FontColor("#0F766E");
                                                tc.Item().Text(v.TreatmentsSummary).FontSize(8.5f).SemiBold().FontColor("#134E4A");
                                            });
                                    }

                                    RenderRxSection(vc, "MEDICINES DISPENSED AT CLINIC", v.InClinicItems);
                                    RenderRxSection(vc, "MEDICINES TO BUY AT PHARMACY", v.ExternalItems);

                                    if (v.Addendums.Count > 0)
                                    {
                                        vc.Item().PaddingTop(2).Background("#FFFBEB").Border(0.5f).BorderColor("#FDE68A")
                                            .PaddingHorizontal(8).PaddingVertical(5).Column(ac =>
                                            {
                                                ac.Spacing(2);
                                                ac.Item().Text("ADDENDUMS").FontSize(6.5f).Bold().FontColor("#B45309");
                                                foreach (var a in v.Addendums)
                                                    ac.Item().Text($"[{a.CreatedAtLocal}] {a.AuthorName}: {a.NoteText}").FontSize(7.5f).FontColor("#78350F");
                                            });
                                    }
                                });
                            });
                        }
                    }
                });

                page.Footer().Row(r =>
                {
                    r.RelativeItem().Text($"Generated: {m.GeneratedAtLocal} • MedLedger").FontSize(7).FontColor(Colors.Grey.Darken1);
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
                            row.ConstantItem(isA5 ? 40 : 50).Height(isA5 ? 40 : 50).AlignMiddle().Image(m.ClinicLogoAbsPath).FitArea();
                            row.ConstantItem(12);
                        }
                        row.RelativeItem().AlignMiddle().Column(c =>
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
