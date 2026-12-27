using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace TraceLens
{
    sealed class Change
    {
        public string Scope, Metric, Unit, Status, Notes;
        public double? Before, After;
        public int A, B;
        public double? Delta
        {
            get
            {
                return After - Before;
            }
        }

        public static string Num(double? n)
        {
            return n.HasValue ? n.Value.ToString("0.###", CultureInfo.InvariantCulture) : "-";
        }

        public string Csv()
        {
            return string.Join(",", Scope, Metric, Unit, A.ToString(), B.ToString(), Num(Before), Num(After), Num(Delta), Status);
        }
    }

    sealed class Comparison
    {
        public List<Change> Rows = new List<Change>();
        public string Quality;
        public bool Live;
        public int Exit
        {
            get
            {
                if (Rows.Count == 0 || Rows.Any(r => r.Status == "Quality hold" || r.Status == "Short window"))
                    return 3;
                if (Rows.Any(r => r.Status == "Higher"))
                    return 2;
                if (!Rows.Any(r => r.Status == "Similar" || r.Status == "Lower"))
                    return 3;
                return 0;
            }
        }

        public string Summary
        {
            get
            {
                return Rows.Count(r => r.Status == "Higher") + " higher   /   " + Rows.Count(r => r.Status == "Lower") +
                    " lower   /   " + Rows.Count(r => r.Status == "Similar") + " similar   /   " +
                    Rows.Count(r => r.Status == "Small sample" || r.Status == "Missing side" || r.Status == "Quality hold" ||
                    r.Status == "Short window") + " held";
            }
        }

        static Change Row(string scope, string metric, string unit, int n, int m, double? a,
            double? b, string hold, double threshold, string notes)
        {
            var change = new Change
            {
                Scope = scope,
                Metric = metric,
                Unit = unit,
                A = n,
                B = m,
                Before = a,
                After = b,
                Notes = notes
            };
            change.Status = hold != "" ? hold
                : !a.HasValue || !b.HasValue ? "Missing side"
                : Math.Abs(b.Value - a.Value) < threshold ? "Similar"
                : b > a ? "Higher" : "Lower";
            return change;
        }

        static string QualityText(Capture c)
        {
            return c.Flows.Count(f => f.Protocol == "TCP" && f.Service > 0) + " eligible / " +
                c.Flows.Count + " flows, " + (c.Short + c.Malformed + c.Backwards + c.Unsupported +
                c.Skipped + c.Fragments + (c.Frames - c.Timed)) + " quality flags";
        }

        static double? P95(double[] values)
        {
            if (values.Length == 0)
                return null;
            Array.Sort(values);
            return values[(int)Math.Ceiling(values.Length * .95) - 1];
        }

        static string Examples(IEnumerable<Flow> flows)
        {
            var a = flows.Take(5).Select(f => "#" + f.Id).ToArray();
            return a.Length == 0 ? "none" : string.Join(" ", a);
        }

        static string Hold(bool bad, int a, int b)
        {
            return bad ? "Quality hold"
                : a == 0 || b == 0 ? "Missing side"
                : Math.Min(a, b) < 30 ? "Small sample"
                : "";
        }

        public static Comparison Files(Capture a, Capture b)
        {
            var result = new Comparison
            {
                Quality = "A   " + QualityText(a) + "     |     B   " + QualityText(b)
            };
            bool bad = a.Gate() == 3 || b.Gate() == 3;
            var left = a.Flows.Where(f => f.Service > 0).ToLookup(f => f.Service);
            var right = b.Flows.Where(f => f.Service > 0).ToLookup(f => f.Service);
            var ports = left.Select(g => g.Key)
                .Union(right.Select(g => g.Key))
                .OrderByDescending(k => left[k].Count() + right[k].Count())
                .ThenBy(k => k)
                .ToArray();
            if (ports.Length > 512)
            {
                result.Quality += "   /   Top 512 ports only";
                bad = true;
            }

            foreach (int port in ports.Take(512))
            {
                var x = left[port].ToArray();
                var y = right[port].ToArray();
                string scope = "TCP " + port;
                Action<string, Func<Flow, bool>> fraction = (name, test) =>
                {
                    var affectedBefore = x.Where(test).ToArray();
                    var affectedAfter = y.Where(test).ToArray();
                    result.Rows.Add(Row(scope, name, "% flows", x.Length, y.Length,
                        x.Length == 0 ? (double?)null : 100.0 * affectedBefore.Length / x.Length,
                        y.Length == 0 ? (double?)null : 100.0 * affectedAfter.Length / y.Length,
                        Hold(bad, x.Length, y.Length), 5,
                        "A   " + affectedBefore.Length + " affected flows   " + Examples(affectedBefore) + "\r\nB   " +
                        affectedAfter.Length + " affected flows   " + Examples(affectedAfter) + "\r\nReview threshold: 5 percentage points. Each flow counts once per metric. IDs are local to each file."));
                };
                fraction("Repeated range", f => f.Repeat > 0);
                fraction("Reset", f => f.Reset > 0);
                fraction("Zero window", f => f.Zero > 0);
                fraction("Pending SYN", f => f.Pending);

                // The latency denominator excludes flows without a matched, timed reply.
                var timedBefore = x.Where(f => f.Delay >= 0).ToArray();
                var timedAfter = y.Where(f => f.Delay >= 0).ToArray();
                var beforeP95 = P95(timedBefore.Select(f => f.Delay).ToArray());
                var afterP95 = P95(timedAfter.Select(f => f.Delay).ToArray());
                double cutoff = Math.Max(10, (beforeP95 ?? 0) * .25);
                result.Rows.Add(Row(scope, "SYN reply p95", "ms", timedBefore.Length, timedAfter.Length, beforeP95, afterP95,
                    Hold(bad, timedBefore.Length, timedAfter.Length), cutoff, "A   slowest flows   " + Examples(timedBefore.OrderByDescending(f => f.Delay)) +
                    "\r\nB   slowest flows   " + Examples(timedAfter.OrderByDescending(f => f.Delay)) + "\r\nLatest matched SYN reply per timed flow. Threshold " +
                    Change.Num(cutoff) + " ms. This is not page latency."));
            }

            result.Rows = result.Rows
                .OrderBy(r => r.Status == "Higher" ? 0 : r.Status == "Lower" ? 1 : r.Status == "Similar" ? 2 : 3)
                .ToList();
            return result;
        }

        public static Comparison Windows(Slice[] a, Slice[] b)
        {
            var result = new Comparison
            {
                Live = true
            };
            double da = a.Sum(s => s.Duration), db = b.Sum(s => s.Duration);
            bool gap = a.Concat(b).Any(s => s.Gap);
            string hold = gap ? "Quality hold" : Math.Min(da, db) < 30 ? "Short window" : "";
            result.Quality = "A   " + Change.Num(da) + " seconds     |     B   " + Change.Num(db) +
                " seconds     |     " + (gap ? "Sampling interrupted" : "System counters, normalized by measured duration");
            Action<string, Func<Slice, long>, double> add = (name, metric, floor) =>
            {
                double left = a.Sum(metric) / da, right = b.Sum(metric) / db;
                double limit = Math.Max(floor, left * .25);
                var row = Row("System", name, "per sec", a.Length, b.Length, left, right,
                    hold, limit, "A total   " + a.Sum(metric) + "     B total   " + b.Sum(metric) +
                    "\r\nRate threshold   " + Change.Num(limit) + " per second.\r\nSystem-wide traffic and workload changes can affect these rates.");
                if (hold == "" && (name == "Bytes" || name == "Packets"))
                    row.Status = "Context";
                result.Rows.Add(row);
            };
            add("Retransmits", s => s.Retries, 0.5);
            add("Resets", s => s.Reset, 0.1);
            add("Failed connects", s => s.Pressure, 0.1);
            add("Errors + discards", s => s.Fault, 0.1);
            add("Bytes", s => s.Bytes, 1);
            add("Packets", s => s.Packets, 1);
            return result;
        }
    }
}
