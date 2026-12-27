using System;
using System.IO;
using System.Threading;
using System.Collections.Generic;

namespace TraceLens
{
    internal sealed class CaptureInterface
    {
        public int LinkType;
        public uint SnapLength;
        public double SecondsPerTick = 1e-6;
        public long OffsetSeconds;
        public double PreviousTime = double.MinValue;
    }

    // The reader owns framing and byte order. It never closes the caller's stream.
    internal sealed class CaptureReader
    {
        const int MaxRecordBytes = 16 * 1024 * 1024;
        const int MaxInterfaces = 4096;
        const uint SectionHeader = 0x0A0D0D0A;
        const uint Classic = 0xA1B2C3D4;
        const uint Nanoseconds = 0xA1B23C4D;
        readonly Stream input;
        readonly Capture capture = new Capture();
        readonly List<CaptureInterface> interfaces = new List<CaptureInterface>();
        readonly byte[] header = new byte[24];
        byte[] body = new byte[4096];
        bool littleEndian;
        int section;
        public CaptureReader(Stream stream)
        {
            if (stream == null)
                throw new ArgumentNullException("stream");
            if (!stream.CanSeek || !stream.CanRead)
                throw new ArgumentException("A readable, seekable stream is required.");
            input = stream;
        }

        void Require(bool valid, string message)
        {
            if (!valid)
                throw new InvalidDataException(message + " (reader position " + input.Position + ")");
        }

        // A Stream.Read call can return a partial record even before EOF.
        void Fill(byte[] buffer, int count)
        {
            int position = 0;
            while (position < count)
            {
                int read = input.Read(buffer, position, count - position);
                Require(read > 0, "Incomplete capture record.");
                position += read;
            }
        }

        void ReadBody(int count)
        {
            Require(count >= 0 && count <= MaxRecordBytes && count <= input.Length - input.Position, "Invalid record size.");
            if (body.Length < count)
                body = new byte[Math.Max(count, body.Length * 2 > MaxRecordBytes ? MaxRecordBytes : body.Length * 2)];
            Fill(body, count);
        }

        static uint BigEndian(byte[] data, int offset)
        {
            return (uint)data[offset] << 24 | (uint)data[offset + 1] << 16 | (uint)data[offset + 2] << 8 | data[offset + 3];
        }

        int UInt16(byte[] data, int offset)
        {
            return littleEndian ? data[offset] | data[offset + 1] << 8 : data[offset] << 8 | data[offset + 1];
        }

        uint UInt32(byte[] data, int offset)
        {
            return littleEndian ? (uint)UInt16(data, offset) | (uint)UInt16(data, offset + 2) << 16 : BigEndian(data, offset);
        }

        public Capture Read(CancellationToken token, Action<int> progress)
        {
            token.ThrowIfCancellationRequested();
            long start = input.Position;
            Fill(header, 4);
            uint magic = BigEndian(header, 0);
            bool nextGeneration = magic == SectionHeader;
            capture.Format = nextGeneration ? "PCAPNG" : "PCAP";
            if (nextGeneration)
                input.Position = start;
            else
                ReadClassicHeader(magic);
            int previous = -1;
            while (input.Position < input.Length)
            {
                token.ThrowIfCancellationRequested();
                if (progress != null)
                {
                    int percent = (int)(100.0 * (input.Position - start) / (input.Length - start));
                    if (previous != percent)
                        progress(percent);
                    previous = percent;
                }

                if (nextGeneration)
                    ReadBlock();
                else
                    ReadClassicPacket();
            }

            token.ThrowIfCancellationRequested();
            capture.Finish();
            if (progress != null)
                progress(100);
            return capture;
        }

        void ReadClassicHeader(uint magic)
        {
            littleEndian = magic == 0xD4C3B2A1 || magic == 0x4D3CB2A1;
            Require(littleEndian || magic == Classic || magic == Nanoseconds, "Expected PCAP or PCAPNG.");
            Fill(header, 20);
            Require(UInt16(header, 0) == 2 && UInt16(header, 2) == 4, "Unsupported PCAP version.");
            interfaces.Add(new CaptureInterface { LinkType = (int)(UInt32(header, 16) & 0xffff),
                SnapLength = UInt32(header, 12), SecondsPerTick = magic == Nanoseconds || magic == 0x4D3CB2A1 ? 1e-9 : 1e-6 });
        }

        void ReadClassicPacket()
        {
            Fill(header, 16);
            var link = interfaces[0];
            uint captured = UInt32(header, 8), wire = UInt32(header, 12);
            double fraction = UInt32(header, 4) * link.SecondsPerTick;
            Require(captured <= MaxRecordBytes && captured <= wire && fraction < 1, "Invalid packet length or timestamp.");
            ReadBody((int)captured);
            capture.Decode(body, 0, (int)captured, wire, link, 0, section, UInt32(header, 0) + fraction);
        }

        void ReadBlock()
        {
            Fill(header, 8);
            bool startsSection = BigEndian(header, 0) == SectionHeader;
            if (startsSection)
            {
                // Each new section can change byte order, even within a single file.
                Fill(body, 4);
                uint order = BigEndian(body, 0);
                Require(order == 0x1A2B3C4D || order == 0x4D3C2B1A, "Invalid section byte order.");
                littleEndian = order == 0x4D3C2B1A;
                interfaces.Clear();
                section++;
            }

            uint length = UInt32(header, 4);
            Require(length >= (startsSection ? 28 : 12) && length <= MaxRecordBytes && length % 4 == 0, "Invalid PCAPNG block length.");
            int count = (int)length - (startsSection ? 12 : 8);
            ReadBody(count);
            int end = count - 4;
            Require(UInt32(body, end) == length, "PCAPNG block lengths disagree.");
            switch (UInt32(header, 0))
            {
                case SectionHeader:
                    Require(UInt16(body, 0) == 1, "Unsupported PCAPNG version.");
                    break;
                case 1:
                    ReadInterface(end);
                    break;
                case 2:
                    ReadTimedPacket(end, true);
                    break;
                case 3:
                    ReadSimplePacket(end);
                    break;
                case 6:
                    ReadTimedPacket(end, false);
                    break;
                default:
                    capture.Ignored++;
                    break;
            }
        }

        void ReadInterface(int end)
        {
            Require(end >= 8 && interfaces.Count < MaxInterfaces, "Incomplete interface or interface limit reached.");
            var link = new CaptureInterface
            {
                LinkType = UInt16(body, 0),
                SnapLength = UInt32(body, 4)
            };
            for (int position = 8; position < end;)
            {
                Require(position + 4 <= end, "Incomplete interface option.");
                int option = UInt16(body, position), size = UInt16(body, position + 2);
                position += 4;
                Require(position + size <= end, "Interface option exceeds block.");
                if (option == 0)
                    break;
                if (option == 9)
                {
                    Require(size == 1, "Invalid timestamp precision.");
                    byte resolution = body[position];
                    link.SecondsPerTick = Math.Pow(resolution < 128 ? 10 : 2, -(resolution & 127));
                }

                if (option == 14)
                {
                    Require(size == 8, "Invalid timestamp offset.");
                    ulong high = UInt32(body, position + (littleEndian ? 4 : 0));
                    uint low = UInt32(body, position + (littleEndian ? 0 : 4));
                    link.OffsetSeconds = unchecked((long)((high << 32) | low));
                }

                position += (size + 3) & ~3;
            }

            interfaces.Add(link);
        }

        void ReadTimedPacket(int end, bool obsolete)
        {
            Require(end >= 20, "Incomplete packet block.");
            uint id = obsolete ? (uint)UInt16(body, 0) : UInt32(body, 0);
            uint captured = UInt32(body, 12), wire = UInt32(body, 16);
            Require(id < interfaces.Count && captured <= end - 20 && captured <= wire, "Unknown interface or invalid packet length.");
            var link = interfaces[(int)id];
            double ticks = UInt32(body, 4) * 4294967296.0 + UInt32(body, 8);
            capture.Decode(body, 20, (int)captured, wire, link, (int)id, section, ticks * link.SecondsPerTick + link.OffsetSeconds);
        }

        void ReadSimplePacket(int end)
        {
            Require(end >= 4 && interfaces.Count > 0, "Missing simple packet interface.");
            var link = interfaces[0];
            uint wire = UInt32(body, 0);
            uint captured = link.SnapLength == 0 ? wire : Math.Min(wire, link.SnapLength);
            Require(captured <= end - 4 && ((captured + 3u) & ~3u) == end - 4, "Invalid simple packet padding.");
            capture.Decode(body, 4, (int)captured, wire, link, 0, section, double.NaN);
        }
    }
}
