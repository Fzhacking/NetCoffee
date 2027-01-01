using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace NetCoffee
{
    /// <summary>
    /// A very small PDF writer: A4 pages, Helvetica / Helvetica-Bold (built into every PDF viewer, so nothing is
    /// embedded), filled rectangles, lines and text. Coordinates are in points with y measured down from the top.
    /// Written by hand so the app keeps needing nothing beyond the .NET Framework that ships with Windows.
    /// </summary>
    public class PdfDoc
    {
        public const double PW = 595.28, PH = 841.89;   // A4
        readonly List<StringBuilder> pages = new List<StringBuilder>();
        StringBuilder cur;

        // Helvetica advance widths for characters 32..126, in 1/1000 of the font size
        static readonly int[] Widths = {
            278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
            556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
            1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
            667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
            333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556,
            556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584 };
        static readonly Encoding Cp1252 = Encoding.GetEncoding(1252);

        public int PageCount { get { return pages.Count; } }
        public void NewPage() { cur = new StringBuilder(); cur.Append("1 j 1 J\n"); pages.Add(cur); }
        public void SelectPage(int index) { cur = pages[index]; }

        static string N(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }

        static string Rgb(string hex)
        {
            int v = int.Parse(hex.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return N(((v >> 16) & 255) / 255.0) + " " + N(((v >> 8) & 255) / 255.0) + " " + N((v & 255) / 255.0);
        }

        public void Rect(double x, double y, double w, double h, string fillHex)
        {
            cur.Append(Rgb(fillHex)).Append(" rg ").Append(N(x)).Append(' ').Append(N(PH - y - h)).Append(' ').Append(N(w)).Append(' ').Append(N(h)).Append(" re f\n");
        }

        public void Line(double x1, double y1, double x2, double y2, string hex, double width)
        {
            Polyline(new[] { x1, y1, x2, y2 }, hex, width);
        }

        /// <summary>xy holds x0, y0, x1, y1, ...</summary>
        public void Polyline(IList<double> xy, string hex, double width)
        {
            if (xy.Count < 4) return;
            cur.Append(Rgb(hex)).Append(" RG ").Append(N(width)).Append(" w ");
            for (int i = 0; i + 1 < xy.Count; i += 2)
                cur.Append(N(xy[i])).Append(' ').Append(N(PH - xy[i + 1])).Append(i == 0 ? " m " : " l ");
            cur.Append("S\n");
        }

        /// <summary>y is the text baseline. align: 0 = x is the left edge, 1 = the centre, 2 = the right edge.</summary>
        public void Text(double x, double y, string s, double size, bool bold, string hex, int align = 0)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (align != 0) x -= Width(s, size, bold) * (align == 1 ? 0.5 : 1);
            cur.Append("BT ").Append(Rgb(hex)).Append(" rg /").Append(bold ? "F2" : "F1").Append(' ').Append(N(size)).Append(" Tf ")
               .Append(N(x)).Append(' ').Append(N(PH - y)).Append(" Td (").Append(Escape(s)).Append(") Tj ET\n");
        }

        public static double Width(string s, double size, bool bold)
        {
            double w = 0;
            foreach (char c in s) w += c >= 32 && c <= 126 ? Widths[c - 32] : 556;
            return w * size / 1000 * (bold ? 1.06 : 1);   // Helvetica-Bold runs about 6% wider; close enough for layout
        }

        /// <summary>Shortens s with "..." until it fits maxWidth.</summary>
        public static string Fit(string s, double maxWidth, double size, bool bold)
        {
            if (string.IsNullOrEmpty(s) || Width(s, size, bold) <= maxWidth) return s ?? "";
            int n = s.Length;
            while (n > 0 && Width(s.Substring(0, n) + "...", size, bold) > maxWidth) n--;
            return s.Substring(0, n).TrimEnd() + "...";
        }

        static string Escape(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            foreach (char ch in s)
            {
                char c = ch < 32 ? ' ' : ch;
                if (c == '\\' || c == '(' || c == ')') sb.Append('\\').Append(c);
                else if (c <= 126) sb.Append(c);
                else
                {
                    byte b = Cp1252.GetBytes(new[] { c })[0];   // not in WinAnsi: comes back as '?'
                    sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
                }
            }
            return sb.ToString();
        }

        static byte[] Zlib(byte[] data)
        {
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78); ms.WriteByte(0x9C);
                using (var ds = new DeflateStream(ms, CompressionMode.Compress, true)) ds.Write(data, 0, data.Length);
                uint a = 1, b = 0;
                foreach (byte x in data) { a = (a + x) % 65521; b = (b + a) % 65521; }
                uint adler = (b << 16) | a;
                ms.WriteByte((byte)(adler >> 24)); ms.WriteByte((byte)(adler >> 16)); ms.WriteByte((byte)(adler >> 8)); ms.WriteByte((byte)adler);
                return ms.ToArray();
            }
        }

        public void Save(string path, string title)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                var offsets = new List<long>();
                Action<string> w = s => { byte[] b = Encoding.ASCII.GetBytes(s); fs.Write(b, 0, b.Length); };
                Action<string> obj = body => { offsets.Add(fs.Position); w(offsets.Count + " 0 obj\n" + body + "\nendobj\n"); };

                w("%PDF-1.4\n");
                fs.Write(new byte[] { (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' }, 0, 6);
                const int first = 6;   // object number of the first page; each page uses two objects (page, content)
                var kids = new StringBuilder();
                for (int i = 0; i < pages.Count; i++) kids.Append(first + i * 2).Append(" 0 R ");
                obj("<< /Type /Catalog /Pages 2 0 R >>");
                obj("<< /Type /Pages /Kids [ " + kids + "] /Count " + pages.Count + " >>");
                obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
                obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
                obj("<< /Title (" + Escape(title) + ") /Producer (NetCoffee) /CreationDate (D:" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ") >>");
                for (int i = 0; i < pages.Count; i++)
                {
                    obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + N(PW) + " " + N(PH) + "] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents " + (first + i * 2 + 1) + " 0 R >>");
                    byte[] z = Zlib(Encoding.ASCII.GetBytes(pages[i].ToString()));
                    offsets.Add(fs.Position);
                    w(offsets.Count + " 0 obj\n<< /Length " + z.Length + " /Filter /FlateDecode >>\nstream\n");
                    fs.Write(z, 0, z.Length);
                    w("\nendstream\nendobj\n");
                }
                long xref = fs.Position;
                w("xref\n0 " + (offsets.Count + 1) + "\n0000000000 65535 f \n");
                foreach (long o in offsets) w(o.ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
                w("trailer\n<< /Size " + (offsets.Count + 1) + " /Root 1 0 R /Info 5 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
            }
        }
    }

    /// <summary>The downloadable report: summary, speed chart, online/offline strip and every table of the History window.</summary>
    public static class PdfReport
    {
        const double M = 40, W = PdfDoc.PW - 2 * M, Top = 48, Bottom = PdfDoc.PH - 46;
        const double RowH = 12, HeadH = 14, CellFont = 7.5;
        const string Ink = "#1B2228", Grey = "#6B7A86", Rule = "#D9DFE4", Panel = "#F3F5F7", Zebra = "#F8F9FA", HeadFill = "#E6EAEE",
            Blue = "#2F7FD9", Green = "#1E9E5A", Amber = "#C77700", Red = "#D93636", NoData = "#D9DFE4";

        /// <summary>Rows per page in the three-across list of connectivity checks (used to estimate page counts).</summary>
        public static int ChecksPerPage { get { return 3 * (int)((Bottom - Top - 12 - HeadH) / RowH); } }

        public static string DefaultFileName(ReportData d)
        {
            string range = d.RangeDays == 0 ? "today" : d.RangeDays > 0 ? d.RangeDays + "-days" : "all";
            return "NetCoffee-report-" + range + "-" + d.RangeEnd.ToString("yyyy-MM-dd") + ".pdf";
        }

        /// <summary>Command line: NetCoffee.exe --pdf [file.pdf] [today|7|30|all] [--summary]. Returns the exit code.</summary>
        public static int RunCli(string[] args)
        {
            try
            {
                int days = -1; string path = null; bool allChecks = true;
                foreach (string a in args)
                {
                    string s = a.ToLowerInvariant();
                    if (s == "--pdf") continue;
                    if (s == "--summary") allChecks = false;
                    else if (s == "today") days = 0;
                    else if (s == "7" || s == "30") days = int.Parse(s);
                    else if (s == "all") days = -1;
                    else if (!s.StartsWith("--")) path = a;
                }
                var data = ReportBuilder.Build(LogReader.Read(Config.LogPath), days, DateTime.Now);
                if (path == null) path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), DefaultFileName(data));
                Write(path, data, allChecks);
                return 0;
            }
            catch { return 1; }
        }

        /// <summary>allChecks: list every connectivity check; otherwise collapse them into online / offline periods.</summary>
        public static void Write(string path, ReportData d, bool allChecks)
        {
            var doc = new PdfDoc();
            doc.NewPage();
            string fmt = "dd MMM yyyy HH:mm";
            string rangeText = d.RangeName + ":  " + d.RangeStart.ToString(fmt) + "  to  " + d.RangeEnd.ToString(fmt);

            // title
            doc.Text(M, 62, "NetCoffee report", 21, true, Ink);
            doc.Text(M + W, 52, "Generated " + DateTime.Now.ToString(fmt), 8.5, false, Grey, 2);
            doc.Text(M + W, 64, d.LogRowCount.ToString("N0") + " log rows", 8.5, false, Grey, 2);
            doc.Text(M, 79, rangeText, 10, false, Grey);
            doc.Rect(M, 88, W, 1.5, Blue);
            double y = 100;

            // summary tiles, four across
            const int perRow = 4; const double gap = 8, tileH = 48;
            double tileW = (W - gap * (perRow - 1)) / perRow;
            for (int i = 0; i < d.Tiles.Count; i++)
            {
                var t = d.Tiles[i];
                double x = M + (i % perRow) * (tileW + gap), ty = y + (i / perRow) * (tileH + gap);
                doc.Rect(x, ty, tileW, tileH, Panel);
                doc.Text(x + 9, ty + 13, t.Label, 6.5, true, Grey);
                doc.Text(x + 9, ty + 30, PdfDoc.Fit(t.Value, tileW - 18, 13.5, false), 13.5, false, ToneColour(t.Tone));
                doc.Text(x + 9, ty + 41, PdfDoc.Fit(t.Sub, tileW - 18, 6.5, false), 6.5, false, Grey);
            }
            y += ((d.Tiles.Count + perRow - 1) / perRow) * (tileH + gap) + 12;

            y = DrawChart(doc, d, y);
            y = DrawTimeline(doc, d, y);

            // tables, newest first like the History window
            var outages = d.Outages.AsEnumerable().Reverse().Select(o => new[] { o.Started, o.Ended, o.Duration, o.Worst, o.FailedChecks.ToString() }).ToList();
            y = Table(doc, y, "Outages", new[] { "Started", "Back online", "Duration", "Worst status", "Failed checks" },
                new[] { .24, .24, .17, .18, .17 }, new[] { 0, 0, 0, 0, 2 }, outages, 1, "No outages in this range.");

            var ips = d.Ips.AsEnumerable().Reverse().Select(r => new[] { r.Since, r.Ip, r.Isp, r.Location }).ToList();
            y = Table(doc, y, "IP / ISP changes", new[] { "Since", "Public IP", "ISP", "Location" },
                new[] { .22, .2, .33, .25 }, new[] { 0, 0, 0, 0 }, ips, 1, "No IP or ISP information in this range.");

            var speed = d.Speed.AsEnumerable().Reverse().Select(s => new[] { s.Time.ToString(ReportBuilder.TimeFmt), Num(s.Down), Num(s.Up), Num(s.Ping), Num(s.Jitter), s.Status, s.Note }).ToList();
            y = Table(doc, y, "Speed tests", new[] { "Time", "Download Mbps", "Upload Mbps", "Ping ms", "Jitter ms", "Status", "Note" },
                new[] { .19, .13, .12, .09, .09, .1, .28 }, new[] { 0, 2, 2, 2, 2, 0, 0 }, speed, 1, "No speed tests in this range.");

            if (allChecks)
            {
                var checks = d.Checks.AsEnumerable().Reverse().Select(c => new[] { c.Time.ToString(ReportBuilder.TimeFmt), c.Status, Num(c.Ping) }).ToList();
                Table(doc, y, "Connectivity checks", new[] { "Time", "Status", "Ping ms" },
                    new[] { .5, .23, .27 }, new[] { 0, 0, 2 }, checks, 3, "No connectivity checks in this range.");
            }
            else
            {
                var periods = ReportBuilder.CheckPeriods(d.Checks); periods.Reverse();
                Table(doc, y, "Connectivity checks, as periods (" + d.Checks.Count.ToString("N0") + " checks)", new[] { "From", "To", "Status", "Duration", "Checks", "Avg ping" },
                    new[] { .23, .23, .14, .14, .12, .14 }, new[] { 0, 0, 0, 0, 2, 2 }, periods, 1, "No connectivity checks in this range.");
            }

            // footers, now that the page count is known
            for (int i = 0; i < doc.PageCount; i++)
            {
                doc.SelectPage(i);
                doc.Rect(M, PdfDoc.PH - 34, W, 0.5, Rule);
                doc.Text(M, PdfDoc.PH - 22, "NetCoffee  -  " + rangeText, 7.5, false, Grey);
                doc.Text(M + W, PdfDoc.PH - 22, "Page " + (i + 1) + " of " + doc.PageCount, 7.5, false, Grey, 2);
            }
            doc.Save(path, "NetCoffee report - " + d.RangeName);
        }

        static string Num(double? v) { return v.HasValue ? v.Value.ToString("0.#") : ""; }

        static string ToneColour(string tone)
        {
            switch (tone)
            {
                case "good": case "up": return Green;
                case "warn": return Amber;
                case "bad": return Red;
                case "down": return Blue;
                case "hint": return Grey;
                default: return Ink;
            }
        }

        static string StatusColour(string cell)
        {
            switch (cell)
            {
                case "Online": return Green;
                case "Limited": return Amber;
                case "Offline": case "ongoing": return Red;
                default: return Ink;
            }
        }

        // ------------------------------------------------------------------ speed chart
        static double DrawChart(PdfDoc doc, ReportData d, double y)
        {
            const double L = 26, R = 2, plotH = 140;
            doc.Text(M, y + 8, "SPEED  -  Mbps over time", 7, true, Grey);
            var pts = d.Speed.Where(r => r.Down.HasValue).ToList();
            if (pts.Count > 0)
            {
                doc.Rect(M + W - 112, y + 3, 8, 3, Blue); doc.Text(M + W - 100, y + 8, "download", 7, false, Grey);
                doc.Rect(M + W - 52, y + 3, 8, 3, Green); doc.Text(M + W - 40, y + 8, "upload", 7, false, Grey);
            }
            y += 16;
            double maxV = ReportBuilder.NiceMax(pts.Count > 0 ? pts.Max(p => Math.Max(p.Down ?? 0, p.Up ?? 0)) : 100);
            long x0 = d.RangeStart.Ticks, x1 = d.RangeEnd.Ticks;
            if (x1 <= x0) x1 = x0 + TimeSpan.TicksPerMinute;
            double pw = W - L - R;
            Func<long, double> X = t => M + L + (double)(t - x0) / (x1 - x0) * pw;
            Func<double, double> Y = v => y + (1 - Math.Min(v, maxV) / maxV) * plotH;

            for (int i = 0; i <= 4; i++)
            {
                double v = maxV * i / 4;
                doc.Line(M + L, Y(v), M + L + pw, Y(v), Rule, 0.5);
                doc.Text(M + L - 5, Y(v) + 2.5, v.ToString("0"), 7, false, Grey, 2);
            }
            string fmt = d.TimeFormat;
            for (int i = 0; i <= 4; i++)
            {
                long t = x0 + (x1 - x0) / 4 * i;
                doc.Text(X(t), y + plotH + 11, new DateTime(t).ToString(fmt), 7, false, Grey, i == 0 ? 0 : i == 4 ? 2 : 1);
            }
            if (pts.Count == 0) doc.Text(M + L + 8, y + 16, "No speed tests in this range.", 9, false, Grey);
            else
            {
                Series(doc, pts, p => p.Up, Green, X, Y, x0, x1);
                Series(doc, pts, p => p.Down, Blue, X, Y, x0, x1);
            }
            return y + plotH + 26;
        }

        /// <summary>One line of the chart, broken where the app was not running. Long ranges are averaged into 800 steps.</summary>
        static void Series(PdfDoc doc, List<LogRow> pts, Func<LogRow, double?> sel, string colour, Func<long, double> X, Func<double, double> Y, long x0, long x1)
        {
            var times = new List<long>(); var vals = new List<double>();
            foreach (var p in pts) { double? v = sel(p); if (v.HasValue) { times.Add(p.Time.Ticks); vals.Add(v.Value); } }
            long maxGap = TimeSpan.TicksPerMinute * 20;
            if (times.Count > 1600)
            {
                const int buckets = 800;
                double span = (double)(x1 - x0) / buckets;
                var sum = new double[buckets]; var tsum = new double[buckets]; var n = new int[buckets];
                for (int i = 0; i < times.Count; i++)
                {
                    int b = Math.Max(0, Math.Min(buckets - 1, (int)((times[i] - x0) / span)));
                    sum[b] += vals[i]; tsum[b] += times[i] - x0; n[b]++;
                }
                times.Clear(); vals.Clear();
                for (int b = 0; b < buckets; b++) if (n[b] > 0) { times.Add(x0 + (long)(tsum[b] / n[b])); vals.Add(sum[b] / n[b]); }
                maxGap = Math.Max(maxGap, (long)(span * 2.5));
            }
            var xy = new List<double>();
            for (int i = 0; i <= times.Count; i++)
            {
                if (i == times.Count || (i > 0 && times[i] - times[i - 1] > maxGap))
                {
                    if (xy.Count >= 4) doc.Polyline(xy, colour, 1);
                    else if (xy.Count == 2) doc.Rect(xy[0] - 1.2, xy[1] - 1.2, 2.4, 2.4, colour);
                    xy = new List<double>();
                }
                if (i < times.Count) { xy.Add(X(times[i])); xy.Add(Y(vals[i])); }
            }
        }

        // ------------------------------------------------------------------ online/offline strip
        static double DrawTimeline(PdfDoc doc, ReportData d, double y)
        {
            const double h = 10;
            doc.Text(M, y + 8, "ONLINE / OFFLINE", 7, true, Grey);
            y += 14;
            doc.Rect(M, y, W, h, NoData);
            int buckets = (int)W;
            var level = ReportBuilder.TimelineLevels(d.Checks, d.RangeStart, d.RangeEnd, buckets);
            int runStart = 0;
            for (int b = 1; b <= buckets && d.Checks.Count > 0; b++)
            {
                if (b == buckets || level[b] != level[runStart])
                {
                    if (level[runStart] > 0)
                        doc.Rect(M + runStart * W / buckets, y, (b - runStart) * W / buckets, h, level[runStart] == 1 ? Green : level[runStart] == 2 ? Amber : Red);
                    runStart = b;
                }
            }
            string fmt = d.TimeFormat;
            doc.Text(M, y + h + 10, d.RangeStart.ToString(fmt), 7, false, Grey);
            doc.Text(M + W / 2, y + h + 10, "green online  -  amber limited  -  red offline  -  grey no data (app not running)", 7, false, Grey, 1);
            doc.Text(M + W, y + h + 10, d.RangeEnd.ToString(fmt), 7, false, Grey, 2);
            return y + h + 30;
        }

        // ------------------------------------------------------------------ tables
        /// <summary>
        /// Draws a titled table that flows over as many pages as it needs, repeating its header. blocks > 1 lays
        /// narrow tables out side by side, reading down each block and then across. Returns the y below it.
        /// </summary>
        static double Table(PdfDoc doc, double y, string title, string[] heads, double[] fractions, int[] align, List<string[]> rows, int blocks, string emptyText)
        {
            const double pad = 4, blockGap = 10;
            if (y + 20 + HeadH + RowH * 3 > Bottom) { doc.NewPage(); y = Top; }
            doc.Text(M, y + 10, title, 11, true, Ink);
            doc.Text(M + PdfDoc.Width(title, 11, true) + 8, y + 10, rows.Count == 1 ? "1 row" : rows.Count.ToString("N0") + " rows", 8, false, Grey);
            y += 18;
            if (rows.Count == 0)
            {
                doc.Text(M, y + 8, emptyText, 8.5, false, Grey);
                return y + 28;
            }
            double bw = (W - blockGap * (blocks - 1)) / blocks;
            int i = 0;
            while (i < rows.Count)
            {
                if (y + HeadH + RowH > Bottom)
                {
                    doc.NewPage(); y = Top;
                    doc.Text(M, y + 6, title + " (continued)", 7.5, false, Grey);
                    y += 12;
                }
                int fit = (int)((Bottom - y - HeadH) / RowH);
                int per = Math.Min(fit, (int)Math.Ceiling((rows.Count - i) / (double)blocks));
                for (int b = 0; b < blocks && i < rows.Count; b++)
                {
                    double bx = M + b * (bw + blockGap);
                    doc.Rect(bx, y, bw, HeadH, HeadFill);
                    double cx = bx;
                    for (int c = 0; c < heads.Length; c++)
                    {
                        double cw = bw * fractions[c];
                        Cell(doc, cx, y + 9.5, cw, pad, heads[c], 7, true, Grey, align[c]);
                        cx += cw;
                    }
                    for (int r = 0; r < per && i < rows.Count; r++, i++)
                    {
                        double ry = y + HeadH + r * RowH;
                        if (r % 2 == 1) doc.Rect(bx, ry, bw, RowH, Zebra);
                        cx = bx;
                        for (int c = 0; c < heads.Length; c++)
                        {
                            double cw = bw * fractions[c];
                            string s = c < rows[i].Length ? rows[i][c] ?? "" : "";
                            Cell(doc, cx, ry + 8.6, cw, pad, s, CellFont, false, StatusColour(s), align[c]);
                            cx += cw;
                        }
                    }
                }
                y += HeadH + per * RowH;
                doc.Rect(M, y, W, 0.5, Rule);
            }
            return y + 22;
        }

        static void Cell(PdfDoc doc, double x, double baseline, double w, double pad, string s, double size, bool bold, string colour, int align)
        {
            s = PdfDoc.Fit(s, w - 2 * pad, size, bold);
            if (align == 2) doc.Text(x + w - pad, baseline, s, size, bold, colour, 2);
            else doc.Text(x + pad, baseline, s, size, bold, colour);
        }
    }
}
