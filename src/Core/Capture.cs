using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;

namespace TraceLens
{
    public sealed class Capture
    {
        internal SegmentIndex Segments = new SegmentIndex();
        internal Timeline Trace = new Timeline();
        public long Skipped, Frames, Bytes, Short, Other, Malformed, Fragments, Unsupported, Timed, Backwards, Ignored;
        public double First = double.MaxValue, Last = double.MinValue;
        public string Format;
        public readonly List<Flow> Flows = new List<Flow>();
        Dictionary<string, Flow> index = new Dictionary<string, Flow>();
        Dictionary<string, string> hosts = new Dictionary<string, string>();
        public int Hosts { get; private set; }

        public int Duplicates;

        public int Gate()
        {
            if (Flows.Count == 0 || Short + Malformed + Fragments + Unsupported + Skipped + Backwards > 0 || Timed != Frames)
                return 3;
            return Flows.Exists(flow => flow.Review) ? 2 : 0;
        }

        static int ReadNetwork16(byte[] buffer, int position)
        {
            return buffer[position] * 256 + buffer[position + 1];
        }

        static uint ReadNetwork32(byte[] buffer, int position)
        {
            return ((uint)ReadNetwork16(buffer, position) << 16) | (uint)ReadNetwork16(buffer, position + 2);
        }

        public static Capture Read(Stream stream, CancellationToken stop, Action<int> progress)
        {
            return new CaptureReader(stream).Read(stop, progress);
        }

        internal void Finish()
        {
            Hosts = hosts.Count;
            hosts.Clear();
            index.Clear();
        }

        string Alias(byte[] buffer, int position, int addressLength)
        {
            string addressKey = BitConverter.ToString(buffer, position, addressLength), alias;
            if (!hosts.TryGetValue(addressKey, out alias))
            {
                if (hosts.Count >= 200000)
                    throw new InvalidDataException("Host limit reached (200,000).");
                alias = "H" + (hosts.Count + 1).ToString("D4");
                hosts.Add(addressKey, alias);
            }

            return alias;
        }

        internal void Decode(byte[] buffer, int offset, int size, uint wire, CaptureInterface link,
            int interfaceId, int section, double time)
        {
            Frames++;
            var interval = Trace.Frame(time, wire, Frames, size < wire);
            Bytes += wire;
            if (size < wire)
                Short++;
            if (!double.IsNaN(time))
            {
                Timed++;
                First = Math.Min(First, time);
                Last = Math.Max(Last, time);
                if (time < link.PreviousTime)
                    Backwards++;
                link.PreviousTime = time;
            }

            int end = offset + size, etherType;
            string scope = section + "/" + interfaceId;
            switch (link.LinkType)
            {
                case 1: // Ethernet
                    if (size < 14)
                    {
                        Malformed++;
                        return;
                    }

                    etherType = ReadNetwork16(buffer, offset + 12);
                    offset += 14;
                    break;
                case 113: // Linux cooked capture v1
                    if (size < 16)
                    {
                        Malformed++;
                        return;
                    }

                    etherType = ReadNetwork16(buffer, offset + 14);
                    offset += 16;
                    break;
                case 276: // Linux cooked capture v2
                    if (size < 20)
                    {
                        Malformed++;
                        return;
                    }

                    etherType = ReadNetwork16(buffer, offset);
                    offset += 20;
                    break;
                case 101: // Raw IP
                case 228: // IPv4
                case 229: // IPv6
                    if (size == 0 || (link.LinkType == 228 && buffer[offset] >> 4 != 4) || (link.LinkType == 229 &&
                        buffer[offset] >> 4 != 6))
                    {
                        Malformed++;
                        return;
                    }

                    etherType = (buffer[offset] >> 4) == 4 ? 2048 : 34525;
                    break;
                default:
                    Unsupported++;
                    return;
            }

            // Include the VLAN stack in the flow key so overlapping address spaces stay separate.
            for (int tags = 0; etherType == 33024 || etherType == 34984; tags++)
            {
                if (tags >= 4 || offset + 4 > end)
                {
                    Malformed++;
                    return;
                }

                scope += "." + (ReadNetwork16(buffer, offset) & 4095);
                etherType = ReadNetwork16(buffer, offset + 2);
                offset += 4;
            }

            int protocol, addressOffset, addressLength, ipEnd;
            if (etherType == 2048)
            {
                if (offset + 20 > end || buffer[offset] >> 4 != 4)
                {
                    Malformed++;
                    return;
                }

                int ipHeaderBytes = (buffer[offset] & 15) * 4;
                ipEnd = offset + ReadNetwork16(buffer, offset + 2);
                if (ipHeaderBytes < 20 || offset + ipHeaderBytes > Math.Min(ipEnd, end))
                {
                    Malformed++;
                    return;
                }

                if ((ReadNetwork16(buffer, offset + 6) & 16383) != 0)
                {
                    Fragments++;
                    return;
                }

                protocol = buffer[offset + 9];
                addressOffset = offset + 12;
                addressLength = 4;
                offset += ipHeaderBytes;
            }
            else if (etherType == 34525)
            {
                if (offset + 40 > end || buffer[offset] >> 4 != 6)
                {
                    Malformed++;
                    return;
                }

                ipEnd = offset + 40 + ReadNetwork16(buffer, offset + 4);
                addressOffset = offset + 8;
                addressLength = 16;
                protocol = buffer[offset + 6];
                offset += 40;
                for (int position = 0; protocol == 0 || protocol == 43 || protocol == 60 || protocol == 51 || protocol == 44; position++)
                {
                    if (protocol == 44)
                    {
                        Fragments++;
                        return;
                    }

                    if (position >= 12 || offset + 2 > Math.Min(ipEnd, end))
                    {
                        Malformed++;
                        return;
                    }

                    int step = protocol == 51 ? (buffer[offset + 1] + 2) * 4 : (buffer[offset + 1] + 1) * 8;
                    protocol = buffer[offset];
                    offset += step;
                }
            }
            else
            {
                Other++;
                return;
            }

            if (ipEnd > end && size == wire)
            {
                Malformed++;
                return;
            }

            if (protocol != 6 && protocol != 17)
            {
                Other++;
                return;
            }

            end = Math.Min(ipEnd, end);
            if (offset + (protocol == 6 ? 20 : 8) > end)
            {
                Malformed++;
                return;
            }

            int transportHeaderBytes = protocol == 6 ? (buffer[offset + 12] >> 4) * 4 : 8;
            if (transportHeaderBytes < (protocol == 6 ? 20 : 8) || offset + transportHeaderBytes > end ||
                (protocol == 17 && (ReadNetwork16(buffer, offset + 4) < 8 || ReadNetwork16(buffer,
                offset + 4) > ipEnd - offset)))
            {
                Malformed++;
                return;
            }

            string source = Alias(buffer, addressOffset, addressLength) + ":" + ReadNetwork16(buffer,
                offset), destination = Alias(buffer, addressOffset + addressLength, addressLength) +
                ":" + ReadNetwork16(buffer, offset + 2);
            string key = scope + " " + protocol + " " + (String.CompareOrdinal(source, destination) < 0 ? source +
                " " + destination : destination + " " + source);
            Flow flow;
            if (!index.TryGetValue(key, out flow))
            {
                if (Flows.Count >= 100000)
                    throw new InvalidDataException("Flow limit reached (100,000). Split the capture.");
                flow = new Flow
                {
                    A = source,
                    B = destination,
                    Protocol = protocol == 6 ? "TCP" : "UDP",
                    Scope = scope,
                    Id = Flows.Count + 1
                };
                Flows.Add(flow);
                index.Add(key, flow);
            }

            flow.Packets++;
            flow.Bytes += wire;
            if (protocol == 6)
                RecordTcp(buffer, offset, ipEnd - offset - transportHeaderBytes, size == wire,
                    time, interval, flow, source == flow.A ? 0 : 1);
        }

        void RecordTcp(byte[] buffer, int offset, int payloadBytes, bool complete, double time, Slice interval, Flow flow, int direction)
        {
            int flags = buffer[offset + 13];
            // A SYN without ACK or RST identifies the destination port for comparison.
            if ((flags & 0x16) == 2)
            {
                int port = ReadNetwork16(buffer, offset + 2);
                if (flow.Service == 0)
                    flow.Service = port;
                else if (flow.Service != port)
                    flow.Service = -1;
            }

            uint sequence = ReadNetwork32(buffer, offset + 4);
            uint acknowledgment = ReadNetwork32(buffer, offset + 8);
            int window = ReadNetwork16(buffer, offset + 14);
            if (complete)
                Segments.Add(sequence, acknowledgment, payloadBytes, flags,
                    flow.Id * 2 + direction, Frames, time);
            long priorRepeats = flow.Repeat, priorZeroWindows = flow.Zero, priorResets = flow.Reset;
            flow.Observe(this, direction, flags, sequence, acknowledgment, window, payloadBytes, time, Frames);
            if (interval != null)
            {
                interval.Retries += flow.Repeat - priorRepeats;
                interval.Pressure += flow.Zero - priorZeroWindows;
                interval.Reset += flow.Reset - priorResets;
                if (interval.FlowId == 0 && (priorRepeats != flow.Repeat || priorZeroWindows != flow.Zero || priorResets != flow.Reset))
                    interval.FlowId = flow.Id;
            }
        }
    }
}
