using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace TraceLens
{
    static class Checks
    {
        static void TestTimeline()
        {
            var t = new Timeline();
            for (int i = 0; i < 18; i++)
                t.Rows.Add(new Slice { Time = i, Bytes = i == 12 ? 100000 : 100, Reset = i == 14 ? 1 : 0 });
            t.Analyze();
            if (t.Episodes.Count != 1 || t.Episodes[0].Start != 12 || t.Episodes[0].End != 14 ||
                !t.Episodes[0].Recovered || t.Rows[12].Median != 800)
                throw new Exception("Episode logic");
            t.Rows[13].Gap = true;
            t.Analyze();
            if (t.Episodes.Count != 2 || t.Episodes[0].Recovered || t.Rows[14].Reference != 1)
                throw new Exception("Gap handling");
        }

        static void TestPaths()
        {
            var a = new Capture();
            var b = new Capture();
            for (uint i = 1; i <= 12; i++)
            {
                a.Segments.Add(i, 7, 100, 16, 2, i, i);
                if (i != 5)
                    b.Segments.Add(i, 7, 100, 16, 9, i + 2, i + 8);
            }

            b.Segments.Add(4, 7, 100, 16, 9, 99, 100);
            var p = PathReport.Match(a, b);
            var c = p.Paths.Single();
            if (p.Ambiguous != 1 || p.Anchors != 10 || c.MissA.Single() != 5 || c.Offset != 8000 || c.Spread != 0)
                throw new Exception("Pairing");
            a.Segments.Add(99, 7, 100, 16, 2, 199, 210);
            b.Segments.Add(99, 7, 100, 16, 4, 210, 214);
            if (PathReport.Match(a, b).Paths.Count != 0)
                throw new Exception("Ambiguous lane");
        }

        static void TestComparison()
        {
            var a = new Capture();
            var b = new Capture();
            for (int i = 0; i < 40; i++)
            {
                a.Flows.Add(new Flow { Service = 443, Protocol = "TCP", Delay = i });
                b.Flows.Add(new Flow { Service = 443, Protocol = "TCP", Delay = i, Reset = i < 8 ? 1 : 0 });
            }

            var c = Comparison.Files(a, b);
            if (c.Exit != 2 || c.Rows.First().Delta != 20 || c.Rows.Last().After != 37 || Comparison.Files(b, a).Exit != 0)
                throw new Exception("Comparison");
            a.Short++;
            if (Comparison.Files(a, b).Exit != 3)
                throw new Exception("Hold");
            a.Short--;
            a.Flows.Clear();
            if (Comparison.Files(a, b).Exit != 3)
                throw new Exception("Missing");
            var l = new[]
            {
                new Slice
                {
                    Duration = 30,
                    Retries = 30
                }
            };
            var r = new[]
            {
                new Slice
                {
                    Duration = 60,
                    Retries = 60
                }
            };
            if (Comparison.Windows(l, r).Rows.First().Delta != 0)
                throw new Exception("Normalization");
            r[0].Gap = true;
            if (Comparison.Windows(l, r).Exit != 3)
                throw new Exception("Gap");
        }

        sealed class PartialReadStream : MemoryStream
        {
            public PartialReadStream(byte[] input) : base(input)
            {
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                return base.Read(buffer, offset, Math.Min(3, count));
            }
        }

        static void TestReaderContract()
        {
            byte[] data = Hex("aaaa d4c3b2a1 02000400 00000000 00000000 ffff0000 65000000 01000000 00000000 1c000000 1c000000 4500001c 00000000 40110000 c0000201 c0000202 00350035 00080000");
            using (var stream = new PartialReadStream(data))
            {
                stream.Position = 2;
                int last = -1;
                var result = Capture.Read(stream, CancellationToken.None, p =>
                {
                    Assert(p >= last && p <= 100);
                    last = p;
                });
                Assert(last == 100 && stream.CanRead && result.Frames == 1 && result.Hosts == 2);
                stream.Position = 2;
                try
                {
                    Capture.Read(stream, new CancellationToken(true), null);
                    throw new Exception("Cancellation ignored");
                }
                catch (OperationCanceledException)
                {
                    Assert(stream.Position == 2);
                }
            }

            // A second PCAPNG section can switch to big endian.
            var mixed = Read(Hex("0a0d0d0a 1c000000 4d3c2b1a 01000000 ffffffffffffffff 1c000000 " +
                "0a0d0d0a 0000001c 1a2b3c4d 00010000 ffffffffffffffff 0000001c 00000001 00000014 00650000 0000ffff 00000014 00000003 0000002c 0000001c 4500001c 00000000 40110000 c0000201 c0000202 00350035 00080000 0000002c"));
            Assert(mixed.Flows.Single().Scope == "2/0");
        }

        static void Assert(bool ok, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        {
            if (!ok)
                throw new InvalidOperationException("Regression at Checks.cs line " + line);
        }

        static Capture Read(byte[] bytes)
        {
            return Capture.Read(new MemoryStream(bytes), CancellationToken.None, null);
        }

        static byte[] Hex(string s)
        {
            s = s.Replace(" ", "");
            return Enumerable.Range(0, s.Length / 2).Select(i => Convert.ToByte(s.Substring(2 * i, 2), 16)).ToArray();
        }

        static void Reject(byte[] bytes)
        {
            try
            {
                Read(bytes);
            }
            catch (InvalidDataException)
            {
                return;
            }

            throw new Exception("Accepted invalid input");
        }

        public static void Run()
        {
            TestTimeline();
            TestComparison();
            TestPaths();
            TestReaderContract();
            // In-memory format conformance vectors only. Never displayed as user captures.
            string pc = "d4c3b2a1 02000400 00000000 00000000 ffff0000 65000000 ";
            string ip = "4500001c 00000000 40110000 c0000201 c0000202 00350035 00080000";
            string record = "01000000 00000000 1c000000 1c000000 " + ip;
            var a = Read(Hex(pc + record));
            Assert(a.Trace.Rows.Single().Bytes == 28);
            Assert(a.Gate() == 0);
            Assert(new Capture().Gate() == 3);
            Assert(a.Frames == 1 && a.Flows.Single().Protocol == "UDP" && a.Hosts == 2);
            var big = Read(Hex("a1b23c4d 00020004 00000000 00000000 0000ffff 00000065 00000001 1dcd6500 0000001c 0000001c " + ip));
            Assert(big.First == 1.5 && big.Hosts == 2);
            string sh = "0a0d0d0a 1c000000 4d3c2b1a 01000000 ffffffffffffffff 1c000000 ";
            string id = "01000000 14000000 65000000 ffff0000 14000000 ";
            string ep = "06000000 3c000000 00000000 00000000 40420f00 1c000000 1c000000 " + ip + " 3c000000 ";
            string simple = "03000000 2c000000 1c000000 " + ip + " 2c000000 ";
            var cut = Read(Hex(sh + id.Replace("ffff0000", "1b000000") + simple));
            Assert(cut.Short == 1 && cut.Flows.Count == 0 && cut.Timed == 0);
            Reject(Hex(sh + id.Replace("ffff0000", "18000000") + simple));
            Assert(Read(Hex(sh + id + simple)).Flows.Count == 1);
            Assert(Read(Hex(pc.Replace("65000000", "e5000000") + record)).Malformed == 1);
            var ng = Read(Hex(sh + id + ep + sh + id + ep));
            Assert(ng.Flows.Count == 2 && ng.First == 1 && ng.Frames == 2);
            Reject(Hex(sh + ep));
            Reject(Hex(pc + record + "00"));
            Reject(Hex(pc + "00000000 00000000 ffffffff ffffffff"));
            var broken = Hex(sh + id + ep);
            broken[broken.Length - 1] = 1;
            Reject(broken);
            var c = Read(Hex(pc + "00000000 00000000 28000000 28000000 45000028 00000000 40060000 c0000201 c0000202 123401bb ffffffff 00000000 5002ffff 00000000"));
            var rst = Read(Hex(pc + "00000000 00000000 28000000 28000000 45000028 00000000 40060000 c0000201 c0000202 123401bb ffffffff 00000000 5004ffff 00000000"));
            rst.Trace.Analyze();
            Assert(rst.Trace.Episodes.Single().Tags == "Reset" && rst.Trace.Rows.Single().FlowId == 1);
            var f = c.Flows.Single();
            Assert(f.Service == 443);
            Assert(c.Gate() == 2);
            Assert(f.Review && f.Syn == 1);
            f.Observe(c, 1, 18, 5, 0, 50, 0, 0.125, 2);
            Assert(f.Delay == 125 && !f.Review);
            f.Observe(c, 0, 16, 0, 6, 50, 12, 1, 3);
            f.Observe(c, 1, 16, 0, 6, 50, 12, 2, 4);
            Assert(f.Repeat == 0);
            f.Observe(c, 0, 16, 0, 6, 0, 12, 3, 5);
            Assert(f.Repeat == 1 && f.Zero == 1);
            f.Observe(c, 1, 4, 0, 6, 0, 0, 4, 6);
            Assert(f.Reset == 1 && f.Review);
            string v6 = "60000000 00081140 20010db8000000000000000000000001 20010db8000000000000000000000002 0010002000080000";
            Assert(Read(Hex(pc + "01000000 00000000 30000000 30000000 " + v6)).Hosts == 2);
            string vlan = "000000000000000000000000 81000001 0800 ";
            Assert(Read(Hex(pc.Replace("65000000", "01000000") + "01000000 00000000 2e000000 2e000000 " +
                vlan + ip)).Flows.Single().Scope == "0/0.1");
            var packet = Hex(pc + record);
            for (int i = 0; i < packet.Length; i++)
                if (i != 24)
                    Reject(packet.Take(i).ToArray());
            string left = pc, right = pc;
            for (int k = 1; k <= 9; k++)
            {
                string data = " 00000000 29000000 29000000 45000029 00000000 40060000 c0000201 c0000202 123401bb " +
                    k.ToString("X8") + " 00000001 5010ffff 00000000 00";
                left += k.ToString("X2") + "000000" + data;
                if (k != 3)
                    right += (k + 7).ToString("X2") + "000000" + data.Replace("c0000201", "c0000208");
            }

            var route = PathReport.Match(Read(Hex(left)), Read(Hex(right)));
            Assert(!route.Hold && route.Anchors == 8 && route.Paths.Single().MissA.Single() == 3 && route.Paths.Single().Offset == 7000);
            var rand = new Random(7);
            for (int i = 0; i < 2000; i++)
            {
                var x = Hex(pc + record);
                rand.NextBytes(x);
                Array.Copy(packet, x, 40);
                Read(x);
            }
        }
    }
}
