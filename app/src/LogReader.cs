using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace NetCoffee
{
    public class LogRow
    {
        public DateTime Time;
        public string Type, Status, Note;
        public double? Ping, Jitter, Down, Up;
    }

    /// <summary>Reads netcoffee-log.csv (also understands the older NetWidget log, same columns).</summary>
    public static class LogReader
    {
        public static List<LogRow> Read(string path)
        {
            var list = new List<LogRow>();
            if (!File.Exists(path)) return list;
            string text;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs))
                text = sr.ReadToEnd();

            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0 || line.StartsWith("timestamp")) continue;
                string[] p = line.Split(new[] { ',' }, 8);
                if (p.Length < 7) continue;
                DateTime t;
                if (!DateTime.TryParseExact(p[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                var r = new LogRow { Time = t, Type = p[1], Status = p[2], Ping = D(p[3]), Jitter = D(p[4]), Down = D(p[5]), Up = D(p[6]) };
                string note = p.Length > 7 ? p[7] : "";
                if (note.Length >= 2 && note[0] == '"' && note[note.Length - 1] == '"')
                    note = note.Substring(1, note.Length - 2).Replace("\"\"", "\"");
                r.Note = note;
                list.Add(r);
            }
            return list;
        }

        static double? D(string s)
        {
            double v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return null;
        }

        /// <summary>Parses a meta note "ip=..;isp=..;loc=.." into its parts.</summary>
        public static Dictionary<string, string> ParseMeta(string note)
        {
            var d = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(note)) return d;
            foreach (string part in note.Split(';'))
            {
                int i = part.IndexOf('=');
                if (i > 0) d[part.Substring(0, i)] = part.Substring(i + 1);
            }
            return d;
        }
    }
}
