// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Orpheon.Xbox
{
    internal sealed class LyricTimeline
    {
        private static readonly Regex Timestamp = new Regex(@"\[([0-9]{1,5}):([0-5][0-9])(?:[.:]([0-9]{1,3}))?\]");
        private static readonly Regex Offset = new Regex(@"^\[offset\s*:\s*([+-]?[0-9]+)\s*\]$", RegexOptions.IgnoreCase);

        private readonly KeyValuePair<long, string>[] lines;

        private LyricTimeline(KeyValuePair<long, string>[] lines)
        {
            this.lines = lines;
        }

        public int Count => lines.Length;

        public string At(int index)
        {
            return index >= 0 && index < lines.Length ? lines[index].Value : "";
        }

        public int IndexAt(TimeSpan position)
        {
            var low = 0;
            var high = lines.Length;
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                if (lines[middle].Key <= position.TotalMilliseconds)
                    low = middle + 1;
                else
                    high = middle;
            }
            return low - 1;
        }

        public static LyricTimeline FromTimedLines(IEnumerable<KeyValuePair<long, string>> rows)
        {
            return new LyricTimeline((rows ?? Enumerable.Empty<KeyValuePair<long, string>>())
                .GroupBy(row => row.Key)
                .OrderBy(group => group.Key)
                .Select(group => new KeyValuePair<long, string>(
                    group.Key, string.Join("\n", group.Select(row => row.Value).Distinct())))
                .ToArray());
        }

        public static LyricTimeline Parse(string lrc)
        {
            var rows = new List<KeyValuePair<long, string>>();
            var offsetMs = 0;
            using (var reader = new StringReader(lrc ?? ""))
            {
                string raw;
                while ((raw = reader.ReadLine()) != null)
                {
                    var row = raw.Trim().TrimStart('\ufeff');
                    var offsetTag = Offset.Match(row);
                    if (offsetTag.Success)
                    {
                        if (int.TryParse(offsetTag.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                            offsetMs = value;
                        continue;
                    }

                    var stamps = new List<long>();
                    var stamp = Timestamp.Match(row);
                    var end = 0;
                    while (stamp.Success && stamp.Index == end)
                    {
                        var minutes = int.Parse(stamp.Groups[1].Value, CultureInfo.InvariantCulture);
                        var seconds = int.Parse(stamp.Groups[2].Value, CultureInfo.InvariantCulture);
                        var millis = int.Parse(stamp.Groups[3].Value.PadRight(3, '0'), CultureInfo.InvariantCulture);
                        stamps.Add((minutes * 60L + seconds) * 1000 + millis);
                        end = stamp.Index + stamp.Length;
                        stamp = stamp.NextMatch();
                    }

                    var text = row.Substring(end).Trim();
                    foreach (var time in stamps)
                        rows.Add(new KeyValuePair<long, string>(time, text));
                }
            }

            return new LyricTimeline(rows
                .GroupBy(row => row.Key)
                .OrderBy(group => group.Key)
                .Select(group => new KeyValuePair<long, string>(
                    group.Key - offsetMs, string.Join("\n", group.Select(row => row.Value).Distinct())))
                .ToArray());
        }
    }
}
