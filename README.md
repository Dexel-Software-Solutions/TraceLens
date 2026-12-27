# TraceLens 2.2.0 | Two-point TCP diagnostics for Windows

**Engineered by Demiyan Dissanayake**

## Help and support

- [GitHub · Dexel Software Solutions](https://github.com/dexel-software-solutions)
- [Facebook · Demiyan Dissanayake](https://web.facebook.com/demiyan.dissanayake)

Use **About & Support** in the desktop app or run `tracelens-cli.exe --about` to view both addresses offline. Run `tracelens-cli.exe --help` for command syntax. Please omit private traffic and account details from support requests.

## Desktop controls

The white desktop interface keeps a Close button below each secondary window. Press Esc to dismiss the active panel. The main window remains open. Closing Live monitor stops sampling and clears its in-memory history. Closing a live replay resumes sampling only if it was running before replay.

| Command | Shortcut |
| --- | --- |
| Open a capture | Ctrl+O |
| Focus the flow filter | Ctrl+F |
| Close the capture or cancel the current read | Ctrl+W |
| Close a secondary window | Esc |

Clear filters resets the flow category and search box. Close capture removes the loaded table without changing the source file. Smaller screens can scroll the workspace while the panel Close button remains visible.

The build script includes the application icon and runs --ui-test for window layout and dismissal checks. The separate --live-test checks sampling and replay. Both run locally.

## Getting started

**Where did the observations diverge? Did the change help?**

TraceLens is a local Windows desktop and command-line tool for comparing TCP observations, reviewing time windows and tracing a symptom back to its frame numbers. No driver, account or external service is needed. Application data stays in memory. Only open files you are authorized to examine.

| Question | First step | Second step |
| --- | --- | --- |
| Did both sensors see the same data segments? | Open capture at point A | Path Lens, then select point B from the same transfer |
| Did network behavior change after a fix? | Open the before capture | Compare, then select the after capture |
| Can I compare two periods without packet files? | Live monitor, then Record A | Finish A, Record B, Compare |
| When did it start? | Open a capture or start live monitoring | Replay or Incident replay |

## Path Lens

Use simultaneous packet captures of the **same TCP transfer**. Select a flow direction to view the relative timing plot. Click any point to inspect both frame numbers. Each file numbers flows separately. A and B in each flow label refer to its first sender and peer, not the two files.

The reader indexes up to 300,000 distinct TCP signatures per file. Only timed, untruncated data segments qualify. Keys use sequence number, acknowledgment number, TCP flags and declared payload length. No payload comparison or address matching is performed. Repeated keys on either side are ambiguous and discarded. Five or more unique pairs must agree on a one-to-one flow direction. This can tolerate address translation but cannot establish identity. Rewritten sequence numbers, segmentation offload, proxies, capture gaps and unrelated traffic can all distort results.

The summary counts one-sided unique keys across both files. Within a matched direction, the detail panel separates one-sided observations inside the first and last paired frames from those outside. The chart subtracts the median right-minus-left timestamp difference per direction. P95 is the nearest-rank 95th percentile of absolute residuals. Shift compares the median difference in the final and initial thirds. Clock drift, queues and sensor timing are confounded. These are neither one-way latency measurements nor proof of packet loss.

    .\tracelens-cli.exe --path pointA.pcapng pointB.pcapng

The CLI writes per-direction CSV to the terminal. Exit 3 means no confirmed direction, incomplete input quality or a capped index. Exit 1 means a processing error. Exit 0 means candidate matches are available.

## Before and after

Use comparable workloads and capture points. Files are grouped by destination port of an observed initial TCP SYN, excluding ambiguous or missing ports. This can group unrelated services. Flow percentages cover repeated sequence ranges, resets, zero windows and a pending SYN at the end. SYN reply p95 uses the latest valid matched reply delay per eligible flow. Higher and lower labels require 30 eligible flows on both sides and a change of at least five percentage points or, for delay, the greater of 10 ms and 25% of baseline. Thresholds are review heuristics, not significance tests. A quality hold overrides direction. At most 512 ports by combined flow count are displayed.

    .\tracelens-cli.exe --compare before.pcapng after.pcapng

Exit 2 indicates at least one higher metric. Exit 3 takes precedence for capture quality holds or no eligible comparisons. Exit 0 can include individual missing or small groups, so inspect the status column. Exit 1 indicates an input or execution error.

For live A/B, start each measurement manually and wait at least 30 seconds per side. The first partial interval is skipped. Each side stops after 1,800 retained samples. Changes between A and B are excluded. Pauses during recording, missing interface coverage or unavailable TCP families may put the comparison on hold. Rates use measured durations. Review thresholds are the greater of 25% of the baseline rate and 0.5 retransmits/s or 0.1 events/s for other error counters. Packet and byte rates are workload context. Closing the comparison clears both windows.

## Incident replay

- **Live monitor → Incident replay** pauses collection to review up to 3,600 recent counter intervals. Close the replay to resume if the monitor was running. The pause starts a fresh baseline. Offsets count sampled time.
- **Open capture → Replay** groups timestamped PCAP and PCAPNG frames into one-second bins in file order, up to 86,400 bins. Click an orange mark or select a review window. **Inspect flagged flow** jumps to the first TCP flow with an observed repeat, reset or zero window in that bin. This clears the main filters. Volume alone cannot identify a specific flow.
- Drag the slider or press Play to move one interval every 350 ms. The chart follows the selection across up to 120 samples. Gray separators indicate a baseline reset. No data is sent or saved by replay.

### How to interpret a review window

The rate threshold uses the previous 12 to 60 continuous observations. It is the median plus the largest of 64,000 bits/s, the median and six scaled median absolute deviations (scale 1.4826). This heuristic flags upward bursts. It adapts to sustained load and may miss gradual changes. It does not identify an attack.

TCP and quality flags work during warm-up. In file mode the flags include repeated ranges, resets, zero windows and truncation. Live mode uses system retransmits, reset connections, failed connects and interface errors or discards. Signals separated by at most two quiet samples form one review window. Three consecutive unflagged intervals are recorded as a quiet follow-up. This does not prove the underlying issue was resolved.

Capture bins omit untimed packets. Empty seconds are not filled. Gaps between occupied seconds and reverse bin order reset history. File rates are wire bytes per occupied second times eight, including partial boundary seconds. Multiple interfaces can double count traffic. Compare frame evidence before drawing conclusions.

### Terminal review

    .\tracelens-cli.exe .\capture.pcapng --incidents

CSV output includes frame bounds, peak bit rate, quiet follow-up and evidence labels. Exit 3 means no timed rows, omitted untimed frames or a capped timeline. The separate --gate command evaluates flow and capture quality. Timeline.cs contains the detection logic. Replay.cs implements playback.

**Windows x64 • .NET Framework • No capture driver or admin privileges required**

## Live monitor

Open TraceLens.exe and click **Live monitor**. The first sample establishes a baseline. The window tracks inbound and outbound bit rates, combined packets per second, cumulative traffic, peak combined rate, TCP retransmissions, failed connections, resets, interface errors and discards. Pause skips the gap. Reset clears this session. The graph and event list keep up to 120 observations each. Closing the monitor ends sampling and discards the session.

For 30 samples from a terminal in the application folder, run

    .\tracelens-cli.exe --live 30

The CLI accepts 1 to 3600 samples, prints intervals to standard output and saves nothing. The seconds column is actual elapsed time. TCP family mask 1 means IPv4, 2 means IPv6 and 3 means both. Zero means no TCP statistics available. Exit 3 indicates no active interface in the last sample. The GUI live smoke test switch is --live-test.

### Scope and limits

Live mode reads Windows interface and system TCP counters. It uses temporary interface identifiers in memory to match samples. It never opens a packet socket, collects individual packets, writes PCAP files, reads browser sessions or generates test traffic. It cannot identify which process or connection caused a change. TCP counters include system activity such as loopback, while interface totals exclude loopback. Virtual adapters can double count traffic. Newly seen interfaces establish a fresh baseline. Counter decreases are treated as resets. Missing counters can show zero. Rates use elapsed time and sampling can take longer than one second. No attack detection is implied.

Meter.cs is the shared statistics engine. Live.cs implements the chart and session controls. To analyze individual packets, open an existing authorized capture in the main window.


**Which TCP conversations need a second look, and how much of this trace can we trust?**

TraceLens is an offline Windows x64 capture reviewer. Start with a saved packet capture, rank conversations by symptoms, and jump to frame numbers in a full protocol analyzer for verification. A second executable runs the same checks in a local regression test.

## Reviewing a capture

Open **TraceLens.exe** and select a local .pcap, .cap or .pcapng file you are authorized to analyze. Choose **Needs review**, sort by **Repeat** or **RST**, then select a row. The bottom panel lists up to 32 events in file order. Type an alias, port substring or observation into the filter. SYN ms measures time from the first observed SYN of the latest matched attempt to the matching SYN-ACK, including time spent waiting through repeated SYNs.

The UI starts empty. No capture driver, elevation, account, internet access or additional package is needed. This is a file reader, not a live recorder. It does not decrypt application content.

## Automation

Run from PowerShell with your own local capture path.

    .\tracelens-cli.exe .\capture.pcapng --gate
    $LASTEXITCODE

The CLI writes a CSV table to standard output and quality counters to standard error. Without --gate, successful parsing returns 0 even when review is suggested. No report file is automatically created.

| Gate code | Meaning |
| --- | --- |
| 0 | Parsed at least one TCP or UDP flow with no selected review indicators or quality flags |
| 1 | Argument, input or parsing failure |
| 2 | Review a reset, zero window, repeated sequence range or outstanding SYN |
| 3 | Incomplete visibility takes priority over code 2. No flows, missing timestamps, truncation, malformed headers, fragments, unsupported links, reversed time or exhausted range tracking |

Use a controlled test with known expectations before using these signals as a build condition. UDP has no TCP health checks. Code 0 does not certify security, connectivity or complete recording.

## Interpretation and limits

- Classic PCAP 2.4 handles both byte orders and microsecond or nanosecond timestamps. PCAPNG handles section byte order, interfaces, timestamp resolution and offset, enhanced, obsolete and simple packet blocks. Unknown blocks are skipped. Simple packets lack timestamps. The reader uses interface snapshot length to separate captured bytes from padding.
- Ethernet, up to four VLAN tags, raw IP and Linux cooked v1/v2 are supported. IPv4 and IPv6 are decoded with selected IPv6 extension headers. Fragmented IP is counted and skipped. No checksum validation, reassembly, Wi-Fi monitor mode or compressed input.
- A conversation groups both directions by section, interface, VLAN tags, protocol and endpoint pair. A is the first observed sender. Reuse of a tuple can merge connections. The latest pending SYN is tracked. A matching reverse ACK number in SYN-ACK is evidence of a reply, not a complete handshake. A reset clears the outstanding attempt.
- Repeat means identical TCP sequence start and payload length in the same direction, among at most 128 recent distinct ranges per direction. It does not compare content. Duplicate collection, offloading and sequence wrap can distort results. A missing response may be outside the capture window. A reset may be intentional. Check frame evidence before drawing conclusions.
- Wire bytes use the capture's original lengths. Quality counts can overlap. Timestamps on different interfaces need not share a clock. Time reversals are counted per interface.
- Limits include 16 MiB per PCAP record or PCAPNG block, 4096 interfaces per section, 100,000 flows, 200,000 host aliases and 500,000 retained range keys. Reaching the range limit increments the untracked counter. Split very large files before use.
- Raw IP addresses are mapped to aliases in memory in encounter order. Ports, timing and traffic patterns remain sensitive. Aliases are not stable across files. The reader temporarily holds raw record bytes in memory. It does not write captures or upload results. Keep files and terminal output local. Run untrusted input under a restricted account.

## Build from source

On Windows x64 with .NET Framework 4.8, run these commands in the extracted project directory. They use the local C# compiler. No NuGet restore is needed.

    .\build.ps1
    .\TraceLens.exe
    .\tracelens-cli.exe --help

The build treats C# warnings as errors and stops on a failed check. It creates two standalone unsigned executables in the project root. For IDE work, open TraceLens.sln in Visual Studio with the .NET Framework 4.8 targeting pack installed. The solution writes to bin/Release or bin/Debug.

### Code map

| Location | Responsibility |
| --- | --- |
| src/Core/CaptureReader.cs | Read bounded PCAP records and PCAPNG blocks, account for byte order and timestamp precision |
| src/Core/Capture.cs, Flow.cs | Decode link and transport headers, track TCP state and enforce evidence limits |
| src/Core/Timeline.cs, Compare.cs, PathLens.cs | Group review windows, compare cohorts and match two observation points |
| src/Core/Meter.cs | Sample Windows counters and calculate interval deltas |
| src/Desktop | Windows Forms views, filtering, background reads and cancellation |
| src/Cli | Command dispatch, CSV and exit codes |
| tests | Offline checks compiled into the local diagnostics commands and a process-level CLI test |

Both projects link the same Core source files. Each executable works alone. The reader consumes a seekable stream from its current position, leaves it open and reuses a bounded buffer. Decoders must finish processing the current record before requesting the next one.

### Test commands

- Run **.\build.ps1** to check the parser, flow logic, five CLI report modes, startup, support fields and six windows at two sizes. The default layout tests disable live sampling.
- Run **.\build.ps1 -LiveTest** to include Windows counter sampling and replay. This needs an interactive Windows session.
- Run **.\tests\CliContract.ps1 -Baseline 'C:\path\to\previous\tracelens-cli.exe'** to compare CSV output and exit codes against a previous local build. The script creates a temporary test vector and removes it on completion.
- The Windows workflow runs the default build on pushes and pull requests. It does not upload captures or release binaries.

The checks use constructed protocol records. Real paired traces, unusual capture drivers, high-DPI displays and sustained high-volume workloads need additional validation. The application has not undergone an independent security audit.

