using System.Globalization;
using System.Text.Json;

sealed partial class DvdEngine
{
    internal static void CheckMenuMediaTimingProbe()
    {
        var first = new Point(DvdNavigationEvent.NavPacket, [], 0, Vts: 1, Domain: 8, Cell: 2,
            Pgc: 3, Sector: 100, NavStart: 90000, NavEnd: 180000);
        var earlier = first with { Sector = 80, NavStart = 0, NavEnd = 90000 };
        var next = first with { Sector = 120, NavStart = 180000, NavEnd = 270000 };
        var boundary = first with { Event = DvdNavigationEvent.Wait };

        foreach (bool reopenEarlier in new[] { false, true })
        {
            var timing = new MenuMediaTimingProbe(first);
            if (reopenEarlier)
                NativeChecks.Expect(timing.Observe(earlier) == MenuMediaTimingResult.Continue, "Earlier VOBU can be aligned");
            NativeChecks.Expect(timing.Observe(first) == MenuMediaTimingResult.Continue, "Starting NAV aligns without being counted twice");
            NativeChecks.Expect(timing.Observe(next) == MenuMediaTimingResult.Continue && timing.Seconds == 2,
                "Menu media duration includes the starting and following NAV exactly once");
            NativeChecks.Expect(timing.Observe(boundary) == MenuMediaTimingResult.Complete, "Aligned boundary completes timing");
        }

        NativeChecks.Expect(new MenuMediaTimingProbe(first).Observe(next) == MenuMediaTimingResult.Invalid, "Reopening beyond the starting NAV is ambiguous");
        NativeChecks.Expect(new MenuMediaTimingProbe(first).Observe(earlier with { Cell = 3 }) == MenuMediaTimingResult.Invalid, "Alignment cannot cross cells");
        NativeChecks.Expect(new MenuMediaTimingProbe(first).Observe(first with { NavEnd = 180001 }) == MenuMediaTimingResult.Invalid, "Starting NAV clock must match");
        NativeChecks.Expect(new MenuMediaTimingProbe(first).Observe(boundary) == MenuMediaTimingResult.Invalid, "Boundary before alignment is inconclusive");
        var loop = new MenuMediaTimingProbe(first);
        loop.Observe(earlier);
        NativeChecks.Expect(loop.Observe(earlier) == MenuMediaTimingResult.Invalid, "Repeated earlier NAV fails alignment");
    }

    internal async Task CheckMenuFeedback(JsonElement config)
    {
        int[] buttons = config.GetProperty("menuButtons").Deserialize<int[]>()!;
        int nextMenuPgc = config.GetProperty("nextMenuPgc").GetInt32();
        double minimumSeconds = config.GetProperty("minimumSeconds").GetDouble();
        long commandGeneration = 0;

        async Task Navigate(string action, int? button = null, Guid? playbackId = null)
        {
            await Command(JsonSerializer.SerializeToElement(new { action, generation = ++commandGeneration, button, playbackId }));
            if (worker is not null) await worker.WaitAsync(TimeSpan.FromSeconds(30));
        }

        await Navigate("start");
        foreach (int button in buttons)
        {
            NativeChecks.Expect(state == "menu", $"Expected menu before button {button}: {lastEvent}");
            await Navigate("button", button);
        }

        // The last button leads to authored menu-domain video. Its encoder
        // must finish without the VM advancing to the next question for us.
        NativeChecks.Expect(state == "awaitingCompletion" && streamDomain is 4 or 8 && playback != Guid.Empty,
            $"Expected feedback playback before the next menu: {lastEvent}");
        Guid feedback = playback;
        string[] playlist = File.ReadAllLines(Path.Combine(root, feedback.ToString("N"), "index.m3u8"));
        double seconds = playlist.Where(line => line.StartsWith("#EXTINF:", StringComparison.Ordinal))
            .Sum(line => double.Parse(line[8..].TrimEnd(','), CultureInfo.InvariantCulture));
        NativeChecks.Expect(playlist.Contains("#EXT-X-ENDLIST") && seconds >= minimumSeconds,
            $"Expected at least {minimumSeconds:F2}s of complete feedback playback, got {seconds:F2}s");

        await Navigate("complete", playbackId: feedback);
        NativeChecks.Expect(state == "menu" && displayedMenu?.Pgc == nextMenuPgc,
            $"Expected the DVD to advance to menu PGC {nextMenuPgc} after completion: {lastEvent}");
        Console.WriteLine($"PASS menu feedback: {seconds:F2}s of playback before authored menu PGC {nextMenuPgc}");
    }
}
