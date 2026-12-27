using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Linq;

namespace TraceLens
{
    sealed class Meter
    {
        class Sample
        {
            public Dictionary<string, long[]> links = new Dictionary<string, long[]>();
            public long retry, failed, resets, connections, errors, sent;
            public int families;
            public double time;
        }

        Sample last;
        public double Down, Up, Pps, Seconds;
        public long Retry, Failed, Resets, Errors, Drops, Connections, Sent, Rx, Tx, Packets;
        public int Links, Families;
        public bool Changed;

        static long Delta(long a, long b)
        {
            return a >= b ? a - b : 0;
        }

        public bool Tick()
        {
            var current = new Sample();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;
                try
                {
                    var stats = nic.GetIPStatistics();
                    current.links[nic.Id] = new long[]
                    {
                        stats.BytesReceived,
                        stats.BytesSent,
                        stats.UnicastPacketsReceived + stats.UnicastPacketsSent + stats.NonUnicastPacketsReceived + stats.NonUnicastPacketsSent,
                        stats.IncomingPacketsWithErrors + stats.OutgoingPacketsWithErrors,
                        stats.IncomingPacketsDiscarded + stats.OutgoingPacketsDiscarded
                    };
                }
                catch (NetworkInformationException)
                {
                    // An adapter can disappear between enumeration and the counter read.
                }
            }

            var ip = IPGlobalProperties.GetIPGlobalProperties();
            for (int family = 0; family < 2; family++)
            {
                try
                {
                    var tcp = family == 0 ? ip.GetTcpIPv4Statistics() : ip.GetTcpIPv6Statistics();
                    current.retry += tcp.SegmentsResent;
                    current.failed += tcp.FailedConnectionAttempts;
                    current.resets += tcp.ResetConnections;
                    current.connections += tcp.CurrentConnections;
                    current.sent += tcp.SegmentsSent;
                    current.errors += tcp.ErrorsReceived;
                    current.families |= 1 << family;
                }
                catch (NetworkInformationException)
                {
                    // Leave this family out of the availability mask for this sample.
                }
                catch (NotSupportedException)
                {
                    // The other IP family may still have usable counters.
                }
            }

            current.time = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            var previous = last;
            last = current;
            Links = current.links.Count;
            Families = current.families;
            Connections = current.connections;
            if (previous == null || previous.time >= current.time)
                return false;
            Seconds = current.time - previous.time;
            long[] deltas = new long[5];
            Changed = current.links.Count != previous.links.Count || previous.families != current.families;
            foreach (var pair in current.links)
            {
                long[] previousCounters;
                if (!previous.links.TryGetValue(pair.Key, out previousCounters))
                {
                    Changed = true;
                    continue;
                }

                for (int counter = 0; counter < previousCounters.Length; counter++)
                {
                    if (pair.Value[counter] < previousCounters[counter])
                        Changed = true;
                    deltas[counter] += Delta(pair.Value[counter], previousCounters[counter]);
                }
            }

            Rx = deltas[0];
            Tx = deltas[1];
            Packets = deltas[2];
            Down = Rx * 8.0 / Seconds;
            Up = Tx * 8.0 / Seconds;
            Pps = Packets / Seconds;
            Errors = deltas[3];
            Drops = deltas[4];
            Retry = Failed = Resets = Sent = 0;
            // A change of address families also changes the population behind the totals.
            if (current.families == previous.families)
            {
                if (current.retry < previous.retry || current.failed < previous.failed || current.resets < previous.resets || current.sent < previous.sent)
                    Changed = true;
                Retry = Delta(current.retry, previous.retry);
                Failed = Delta(current.failed, previous.failed);
                Resets = Delta(current.resets, previous.resets);
                Sent = Delta(current.sent, previous.sent);
            }

            return true;
        }

        public static string Rate(double v)
        {
            return v >= 1e9 ? (v / 1e9).ToString("0.00") + " Gbps" : v >= 1e6 ? (v / 1e6).ToString("0.00") +
                " Mbps" : v >= 1000 ? (v / 1000).ToString("0.0") + " kbps" : v.ToString("0") +
                " bps";
        }
    }
}
