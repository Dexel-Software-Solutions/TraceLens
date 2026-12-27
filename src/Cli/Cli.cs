using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace TraceLens
{
    internal static class Cli
    {
        const int Error = 1;
        const int Incomplete = 3;
        const string Usage =
            "tracelens-cli file [--gate | --incidents]\n" +
            "tracelens-cli --compare before after\n" +
            "tracelens-cli --path left right\n" +
            "tracelens-cli --live sampleCount\n" +
            "tracelens-cli --test";

        static int Main(string[] args)
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            try
            {
                if (args.Length > 0)
                {
                    switch (args[0])
                    {
                        case "--about":
                        case "--help":
                            Console.WriteLine(Credits.About);
                            if (args[0] == "--help") Console.WriteLine("\n" + Usage);
                            return 0;
                        case "--test":
                            Checks.Run();
                            Console.WriteLine("Parser and flow checks passed.");
                            return 0;
                        case "--live":
                            int count;
                            if (args.Length == 2 && int.TryParse(args[1], out count) && count >= 1 && count <= 3600)
                                return SampleCounters(count);
                            Console.Error.WriteLine("Specify 1 to 3600 samples.");
                            return Error;
                        case "--compare":
                            if (args.Length == 3) return Compare(Read(args[1]), Read(args[2]));
                            break;
                        case "--path":
                            if (args.Length == 3) return Match(Read(args[1]), Read(args[2]));
                            break;
                        default:
                            if (args[0].StartsWith("--", StringComparison.Ordinal)) break;
                            if (args.Length == 1) return Flows(Read(args[0]), false);
                            if (args.Length == 2 && args[1] == "--gate") return Flows(Read(args[0]), true);
                            if (args.Length == 2 && args[1] == "--incidents") return Incidents(Read(args[0]));
                            break;
                    }
                }

                Console.Error.WriteLine(Usage);
                return Error;
            }
            catch (InvalidDataException ex)
            {
                Console.Error.WriteLine(ex.Message);
                return Error;
            }
            catch (Exception ex)
            {
                // Do not print a caller's file paths into a shared CI log.
                Console.Error.WriteLine("TraceLens failed / " + ex.GetType().Name);
                return Error;
            }
        }

        static Capture Read(string file)
        {
            using (var stream = File.OpenRead(file))
                return Capture.Read(stream, CancellationToken.None, null);
        }

        // All emitted fields are numeric or fixed internal labels. Never pass raw capture text.
        static void Row(params object[] values)
        {
            Console.WriteLine(string.Join(",", values));
        }

        static int SampleCounters(int count)
        {
            var meter = new Meter();
            meter.Tick();
            Console.WriteLine("seconds,interfaces,tcp_family_mask,rx_bytes,tx_bytes,packets,tcp_retransmits," +
                              "tcp_failed,tcp_resets,interface_errors,discards,baseline_change");
            for (int i = 0; i < count; i++)
            {
                Thread.Sleep(1000);
                if (!meter.Tick()) continue;
                Row(meter.Seconds.ToString("F3"), meter.Links, meter.Families, meter.Rx, meter.Tx,
                    meter.Packets, meter.Retry, meter.Failed, meter.Resets, meter.Errors, meter.Drops,
                    meter.Changed ? 1 : 0);
            }
            return meter.Links == 0 ? Incomplete : 0;
        }

        static int Compare(Capture before, Capture after)
        {
            var report = Comparison.Files(before, after);
            Console.WriteLine("scope,metric,unit,n_before,n_after,before,after,delta,status");
            foreach (var change in report.Rows) Console.WriteLine(change.Csv());
            Console.Error.WriteLine(report.Quality);
            return report.Exit;
        }

        static int Match(Capture left, Capture right)
        {
            var report = PathReport.Match(left, right);
            Console.WriteLine("left_flow_direction,right_flow_direction,pairs,left_only_interior," +
                              "right_only_interior,median_offset_ms,p95_abs_residual_ms,shift_ms");
            foreach (var path in report.Paths)
                Row(Corridor.Label(path.A), Corridor.Label(path.B), path.Matches.Count,
                    path.MissA.Count, path.MissB.Count, Change.Num(path.Offset),
                    Change.Num(path.Spread), Change.Num(path.Drift));

            Console.Error.WriteLine(report.Description);
            return report.Hold || report.Anchors == 0 ? Incomplete : 0;
        }

        static int Incidents(Capture capture)
        {
            var timeline = capture.Trace;
            timeline.Analyze();
            Console.WriteLine("first_frame,last_frame,peak_bits_per_second,three_quiet_intervals,tags");
            foreach (var episode in timeline.Episodes)
                Row(timeline.Rows[episode.Start].FirstFrame, timeline.Rows[episode.End].LastFrame,
                    timeline.Rows[episode.Peak].Rate, episode.Recovered ? 1 : 0, episode.Tags);

            Console.Error.WriteLine("Intervals {0}, windows {1}, untimed frames {2}, timeline cap {3}",
                timeline.Rows.Count, timeline.Episodes.Count, capture.Frames - capture.Timed, timeline.Limited);
            return timeline.Limited || capture.Frames != capture.Timed || timeline.Rows.Count == 0 ? Incomplete : 0;
        }

        static int Flows(Capture capture, bool gate)
        {
            Console.WriteLine("id,scope,protocol,a,b,packets,wire_bytes,syn,syn_ack,last_reply_ms," +
                              "repeated_ranges,zero_windows,resets,review,observation");
            foreach (var flow in capture.Flows)
                Row(flow.Id, flow.Scope, flow.Protocol, flow.A, flow.B, flow.Packets, flow.Bytes,
                    flow.Syn, flow.Replies, flow.Delay < 0 ? "" : flow.Delay.ToString("0.######"),
                    flow.Repeat, flow.Zero, flow.Reset, flow.Review ? 1 : 0, flow.Finding);

            Console.Error.WriteLine("Frames {0}, flows {1}, review {2}, truncated {3}, malformed {4}, " +
                "fragments {5}, unsupported {6}, untracked {7}, clock reversals {8}, other {9}",
                capture.Frames, capture.Flows.Count, capture.Flows.Count(flow => flow.Review), capture.Short,
                capture.Malformed, capture.Fragments, capture.Unsupported, capture.Skipped, capture.Backwards, capture.Other);
            return gate ? capture.Gate() : 0;
        }
    }
}
