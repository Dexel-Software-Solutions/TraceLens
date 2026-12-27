using System;
using System.Linq;
using System.Collections.Generic;

namespace TraceLens
{
    sealed class Slice
    {
        public double Time, Duration = 1, Median, Limit;
        public long Bytes, Packets, Retries, Reset, Pressure, FirstFrame, LastFrame, Fault;
        public int Reference, FlowId;
        public bool Gap;
        public double Rate
        {
            get
            {
                return Bytes * 8.0 / Duration;
            }
        }

        public bool Burst
        {
            get
            {
                return Reference >= Timeline.Warmup && Rate > Limit;
            }
        }

        public bool Signal
        {
            get
            {
                return Burst || Retries + Reset + Pressure + Fault > 0;
            }
        }

        public string Tags
        {
            get
            {
                var a = new List<string>();
                if (Burst)
                    a.Add("Volume");
                if (Retries > 0)
                    a.Add("Repeat");
                if (Reset > 0)
                    a.Add("Reset");
                if (Pressure > 0)
                    a.Add(FirstFrame > 0 ? "Zero window" : "Failed connect");
                if (Fault > 0)
                    a.Add(FirstFrame > 0 ? "Truncated" : "Interface");
                return string.Join(" + ", a);
            }
        }
    }

    sealed class Episode
    {
        public int Start, End, Peak;
        public bool Recovered;
        public string Tags;

        public override string ToString()
        {
            return "#" + (Start + 1) + "   " + Tags;
        }
    }

    sealed class Timeline
    {
        internal const int Warmup = 12;
        const int HistorySize = 60;
        const int MaxIntervals = 86400;
        const int QuietIntervals = 3;
        const double MinimumRiseBps = 64000;

        public readonly List<Slice> Rows = new List<Slice>();
        public readonly List<Episode> Episodes = new List<Episode>();
        public bool Limited;

        public Slice Frame(double t, uint wire, long frame, bool truncated)
        {
            if (double.IsNaN(t) || Limited)
                return null;
            t = Math.Floor(t);
            Slice sample = Rows.Count == 0 ? null : Rows[Rows.Count - 1];
            if (sample == null || sample.Time != t)
            {
                if (Rows.Count >= MaxIntervals)
                {
                    Limited = true;
                    return null;
                }

                sample = new Slice
                {
                    Time = t,
                    Gap = sample != null && t - sample.Time != 1,
                    FirstFrame = frame
                };
                Rows.Add(sample);
            }

            sample.LastFrame = frame;
            sample.Packets++;
            sample.Bytes += wire;
            if (truncated)
                sample.Fault++;
            return sample;
        }

        static double Median(double[] a)
        {
            Array.Sort(a);
            int i = a.Length / 2;
            return (a[i] + a[(a.Length - 1) / 2]) / 2;
        }

        public void Analyze()
        {
            Episodes.Clear();
            Queue<double> history = new Queue<double>();
            Episode open = null;
            for (int i = 0; i < Rows.Count; i++)
            {
                var sample = Rows[i];
                // Missing observations cannot establish recovery.
                if (sample.Gap)
                {
                    history.Clear();
                    open = null;
                }

                // Evaluate against prior samples only. The current burst cannot raise its own threshold.
                sample.Reference = history.Count;
                sample.Median = sample.Limit = 0;
                if (history.Count >= Warmup)
                {
                    sample.Median = Median(history.ToArray());
                    double mad = Median(history.Select(x => Math.Abs(x - sample.Median)).ToArray());
                    sample.Limit = sample.Median + Math.Max(MinimumRiseBps, Math.Max(6 * 1.4826 * mad, sample.Median));
                }

                history.Enqueue(sample.Rate);
                if (history.Count > HistorySize)
                    history.Dequeue();
                if (sample.Signal)
                {
                    if (open == null)
                    {
                        open = new Episode
                        {
                            Start = i,
                            Peak = i
                        };
                        Episodes.Add(open);
                    }

                    if (sample.Rate > Rows[open.Peak].Rate)
                        open.Peak = i;
                    open.End = i;
                }
                else if (open != null && i - open.End >= QuietIntervals)
                {
                    open.Recovered = true;
                    open = null;
                }
            }

            foreach (var episode in Episodes)
            {
                var labels = new List<string>();
                for (int index = episode.Start; index <= episode.End; index++)
                    foreach (var tag in Rows[index].Tags.Split('+'))
                    {
                        string name = tag.Trim();
                        if (name != "" && !labels.Contains(name))
                            labels.Add(name);
                    }

                episode.Tags = string.Join(" / ", labels.ToArray());
            }
        }
    }
}
