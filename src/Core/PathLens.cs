using System;
using System.Linq;
using System.Collections.Generic;

namespace TraceLens
{
    // No addresses, timestamps or payload bytes participate in the match key.
    struct SegmentKey : IEquatable<SegmentKey>
    {
        public uint Seq, Ack;
        public int Shape;

        public bool Equals(SegmentKey b)
        {
            return Seq == b.Seq && Ack == b.Ack && Shape == b.Shape;
        }

        public override bool Equals(object b)
        {
            return b is SegmentKey && Equals((SegmentKey)b);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return ((int)Seq * 397 ^ (int)Ack) * 31 + Shape;
            }
        }
    }

    sealed class Stamp
    {
        public long Frame;
        public double Time;
        public int Lane, Count = 1;
    }

    sealed class SegmentIndex
    {
        public Dictionary<SegmentKey, Stamp> Items = new Dictionary<SegmentKey, Stamp>();
        public bool Limited;

        public void Add(uint seq, uint ack, int len, int flags, int lane, long frame, double time)
        {
            if (len <= 0 || double.IsNaN(time))
                return;
            var key = new SegmentKey
            {
                Seq = seq,
                Ack = ack,
                Shape = len * 256 + flags
            };
            Stamp existing;
            if (Items.TryGetValue(key, out existing))
            {
                existing.Count++;
                return;
            }

            if (Items.Count >= 300000)
            {
                Limited = true;
                return;
            }

            Items.Add(key, new Stamp { Lane = lane, Frame = frame, Time = time });
        }
    }

    sealed class Pair
    {
        public Stamp A, B;
        public double Difference
        {
            get
            {
                return (B.Time - A.Time) * 1000;
            }
        }
    }

    sealed class Corridor
    {
        public int A, B;
        public List<Pair> Matches = new List<Pair>();
        public List<long> MissA = new List<long>(), MissB = new List<long>();
        public int OutsideA, OutsideB;
        public double Offset, Spread, Drift;

        public static string Label(int lane)
        {
            return "#" + (lane / 2) + (lane % 2 == 0 ? " A>B" : " B>A");
        }

        public static double Median(double[] x)
        {
            Array.Sort(x);
            return (x[(x.Length - 1) / 2] + x[x.Length / 2]) / 2;
        }

        public void Finish()
        {
            Matches.Sort((x, y) => x.A.Frame.CompareTo(y.A.Frame));

            // Center each direction separately. The two clocks need not agree.
            Offset = Median(Matches.Select(p => p.Difference).ToArray());
            var deviations = Matches.Select(p => Math.Abs(p.Difference - Offset)).OrderBy(x => x).ToArray();
            Spread = deviations[(int)Math.Ceiling(deviations.Length * .95) - 1];
            int third = Matches.Count / 3;
            Drift = Median(Matches.Skip(Matches.Count - third).Select(p => p.Difference).ToArray())
                  - Median(Matches.Take(third).Select(p => p.Difference).ToArray());
        }

        public void Missing(Stamp s, bool first)
        {
            long min = first ? Matches[0].A.Frame : MinB, max = first ? Matches.Last().A.Frame : MaxB;
            if (s.Frame > min && s.Frame < max)
                (first ? MissA : MissB).Add(s.Frame);
            else if (first)
                OutsideA++;
            else
                OutsideB++;
        }

        public long MinB = long.MaxValue, MaxB;
    }

    sealed class PathReport
    {
        public List<Corridor> Paths = new List<Corridor>();
        public int Ambiguous, Unmapped, Anchors, OnlyA, OnlyB;
        public bool Hold;
        public string Description
        {
            get
            {
                return Anchors + " paired     /     " + Ambiguous + " ambiguous keys     /     " +
                    Unmapped + " unconfirmed pairs     /     " + OnlyA + " left only     /     " +
                    OnlyB + " right only";
            }
        }

        public static PathReport Match(Capture first, Capture second)
        {
            var leftIndex = first.Segments;
            var rightIndex = second.Segments;
            var result = new PathReport
            {
                Hold = leftIndex.Limited || rightIndex.Limited || first.Gate() == 3 || second.Gate() == 3
            };
            var rightLanesByLeft = new Dictionary<int, HashSet<int>>();
            var leftLanesByRight = new Dictionary<int, HashSet<int>>();
            var candidates = new Dictionary<int, Corridor>();
            foreach (var item in leftIndex.Items)
            {
                Stamp leftStamp = item.Value, rightStamp;
                if (!rightIndex.Items.TryGetValue(item.Key, out rightStamp))
                {
                    if (leftStamp.Count > 1)
                        result.Ambiguous++;
                    else
                        result.OnlyA++;
                    continue;
                }

                if (leftStamp.Count != 1 || rightStamp.Count != 1)
                {
                    result.Ambiguous++;
                    continue;
                }

                if (!rightLanesByLeft.ContainsKey(leftStamp.Lane))
                    rightLanesByLeft[leftStamp.Lane] = new HashSet<int>();
                if (!leftLanesByRight.ContainsKey(rightStamp.Lane))
                    leftLanesByRight[rightStamp.Lane] = new HashSet<int>();
                rightLanesByLeft[leftStamp.Lane].Add(rightStamp.Lane);
                leftLanesByRight[rightStamp.Lane].Add(leftStamp.Lane);
                Corridor path;
                if (!candidates.TryGetValue(leftStamp.Lane, out path))
                    candidates[leftStamp.Lane] = path = new Corridor
                    {
                        A = leftStamp.Lane,
                        B = rightStamp.Lane
                    };
                path.Matches.Add(new Pair { A = leftStamp, B = rightStamp });
                path.MinB = Math.Min(path.MinB, rightStamp.Frame);
                path.MaxB = Math.Max(path.MaxB, rightStamp.Frame);
            }

            // A strong match in one direction can still have multiple candidates in reverse.
            var byLeftLane = new Dictionary<int, Corridor>();
            var byRightLane = new Dictionary<int, Corridor>();
            foreach (var path in candidates.Values)
            {
                if (path.Matches.Count < 5 || rightLanesByLeft[path.A].Count != 1 || leftLanesByRight[path.B].Count != 1)
                {
                    result.Unmapped += path.Matches.Count;
                    continue;
                }

                path.Finish();
                byLeftLane[path.A] = byRightLane[path.B] = path;
                result.Paths.Add(path);
                result.Anchors += path.Matches.Count;
            }

            // Only classify gaps once the lane pairing and frame bounds are known.
            foreach (var entry in leftIndex.Items)
            {
                Corridor path;
                if (entry.Value.Count == 1 && !rightIndex.Items.ContainsKey(entry.Key) && byLeftLane.TryGetValue(entry.Value.Lane, out path))
                    path.Missing(entry.Value, true);
            }

            foreach (var entry in rightIndex.Items)
            {
                if (leftIndex.Items.ContainsKey(entry.Key))
                    continue;
                if (entry.Value.Count > 1)
                {
                    result.Ambiguous++;
                    continue;
                }

                result.OnlyB++;
                Corridor path;
                if (byRightLane.TryGetValue(entry.Value.Lane, out path))
                    path.Missing(entry.Value, false);
            }

            result.Paths = result.Paths
                .OrderByDescending(p => p.MissA.Count + p.MissB.Count)
                .ThenByDescending(p => p.Matches.Count)
                .ToList();
            return result;
        }
    }
}
