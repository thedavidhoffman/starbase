using System.Diagnostics;

sealed partial class DvdEngine
{
    private double? MeasureMenuMediaDuration(Point first, CancellationToken token)
    {
        if (first.Domain is not (4 or 8)) return null;
        using var probe = BeginProbe();
        if (probe is null) return null;

        // A menu clip can carry one MPEG picture with several seconds of audio
        // or silence. Measure its presentation window from the authored NAV
        // clock on a duplicate, leaving all real playback and VM commands intact.
        var watch = Stopwatch.StartNew();
        try
        {
            var timing = new MenuMediaTimingProbe(first);
            for (int i = 0; i < 65536 && watch.Elapsed < TimeSpan.FromSeconds(2); i++)
            {
                token.ThrowIfCancellationRequested();
                var next = Read();
                var result = timing.Observe(next);
                if (result == MenuMediaTimingResult.Complete) return timing.Seconds;
                if (result == MenuMediaTimingResult.Invalid) return null;
            }
        }
        catch (IOException error)
        {
            Console.Error.WriteLine("Menu media timing unavailable: " + error.Message);
        }
        return null;
    }

    private enum MenuMediaTimingResult { Continue, Complete, Invalid }

    private sealed class MenuMediaTimingProbe
    {
        private readonly Point first;
        private Point last;
        private uint? previousSector;
        private bool aligned;
        internal double Seconds { get; private set; }

        internal MenuMediaTimingProbe(Point first)
        {
            this.first = last = first;
            Seconds = NavSeconds(first.NavStart, first.NavEnd);
        }

        internal MenuMediaTimingResult Observe(Point next)
        {
            if (!aligned)
            {
                if (next.Event is DvdNavigationEvent.Still or DvdNavigationEvent.Stop or DvdNavigationEvent.Hop or DvdNavigationEvent.Wait)
                    return MenuMediaTimingResult.Invalid;
                if (next.Event != DvdNavigationEvent.NavPacket) return MenuMediaTimingResult.Continue;
                if (next.Vts != first.Vts || next.Domain != first.Domain || next.Pgc != first.Pgc || next.Cell != first.Cell ||
                    previousSector is uint previous && next.Sector <= previous)
                    return MenuMediaTimingResult.Invalid;
                if (next.Sector < first.Sector)
                {
                    previousSector = next.Sector;
                    return MenuMediaTimingResult.Continue;
                }
                if (next.Sector != first.Sector || next.NavStart != first.NavStart || next.NavEnd != first.NavEnd || EndsPlaybackUnit(first, next))
                    return MenuMediaTimingResult.Invalid;
                aligned = true;
                return MenuMediaTimingResult.Continue;
            }

            if (EndsPlaybackUnit(first, next)) return MenuMediaTimingResult.Complete;
            if (next.Event != DvdNavigationEvent.NavPacket) return MenuMediaTimingResult.Continue;
            if (next.Sector <= last.Sector || next.NavStart != last.NavEnd) return MenuMediaTimingResult.Invalid;
            Seconds += NavSeconds(next.NavStart, next.NavEnd);
            if (Seconds > 600) return MenuMediaTimingResult.Invalid;
            last = next;
            return MenuMediaTimingResult.Continue;
        }
    }
}
