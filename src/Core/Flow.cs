using System.Collections.Generic;

namespace TraceLens
{
    public sealed class Flow
    {
        const int EvidenceLimit = 32, RangesPerDirection = 128, CaptureRangeLimit = 500000;
        const int SynFlag = 2, ResetFlag = 4, AckFlag = 16, FinishFlag = 1;
        public int Id;
        public string A, B, Protocol, Scope;
        public int Service;
        public bool Pending
        {
            get
            {
                return pendingSide >= 0;
            }
        }

        public long Packets, Bytes, Reset, Zero, Repeat, Syn, Replies;
        public double Delay = -1;
        public List<string> Evidence = new List<string>();
        readonly HashSet<ulong>[] seen =
        {
            new HashSet<ulong>(),
            new HashSet<ulong>()
        };
        readonly Queue<ulong>[] order =
        {
            new Queue<ulong>(),
            new Queue<ulong>()
        };
        int pendingSide = -1;
        uint initialSequence;
        double synTime;
        public string Finding
        {
            get
            {
                if (Protocol == "UDP")
                    return "Datagram";
                if (Reset > 0)
                    return "Reset";
                if (Zero > 0)
                    return "Zero window";
                if (pendingSide >= 0)
                    return "No SYN reply";
                if (Repeat > 0)
                    return "Repeated range";
                return Replies > 0 ? "Reply observed" : "Midstream";
            }
        }

        public bool Review
        {
            get
            {
                return Reset + Zero + Repeat > 0 || pendingSide >= 0;
            }
        }

        void Note(long frame, int side, string message)
        {
            if (Evidence.Count < EvidenceLimit)
                Evidence.Add("#" + frame + "    " + (side == 0 ? "A > B" : "B > A") + "    " + message);
        }

        public void Observe(Capture capture, int side, int flags, uint sequence, uint acknowledgment,
            int window, int length, double timestamp, long frame)
        {
            if ((flags & ResetFlag) != 0)
            {
                Reset++;
                pendingSide = -1;
                Note(frame, side, "RST observed");
                return;
            }

            if ((flags & SynFlag) != 0)
            {
                if ((flags & AckFlag) == 0)
                {
                    Syn++;
                    // A repeated SYN belongs to the same attempt. Keep its original timestamp.
                    if (pendingSide != side || sequence != initialSequence)
                    {
                        pendingSide = side;
                        initialSequence = sequence;
                        synTime = timestamp;
                        foreach (var queue in order)
                            queue.Clear();
                        foreach (var set in seen)
                        {
                            capture.Duplicates -= set.Count;
                            set.Clear();
                        }
                    }

                    Note(frame, side, "SYN");
                }
                // TCP sequence numbers wrap at 2^32.
                else if (pendingSide == 1 - side && acknowledgment == unchecked(initialSequence + 1))
                {
                    Replies++;
                    pendingSide = -1;
                    Delay = timestamp >= synTime ? (timestamp - synTime) * 1000 : -1;
                    Note(frame, side, "Matching SYN-ACK");
                }
            }
            else if (window == 0 && (flags & AckFlag) != 0 && (flags & FinishFlag) == 0)
            {
                Zero++;
                Note(frame, side, "Zero receive window");
            }

            if (length > 0)
                TrackRange(capture, side, sequence, length, frame);
        }

        // Exact repeats are evidence only. The same frame may be captured twice.
        void TrackRange(Capture capture, int side, uint sequence, int length, long frame)
        {
            ulong key = ((ulong)sequence << 32) | (uint)length;
            if (seen[side].Contains(key))
            {
                Repeat++;
                Note(frame, side, "Repeated sequence range / " + length + " bytes");
                return;
            }

            if (order[side].Count >= RangesPerDirection)
            {
                seen[side].Remove(order[side].Dequeue());
                capture.Duplicates--;
            }

            if (capture.Duplicates < CaptureRangeLimit)
            {
                seen[side].Add(key);
                order[side].Enqueue(key);
                capture.Duplicates++;
            }
            else
                capture.Skipped++;
        }
    }
}
