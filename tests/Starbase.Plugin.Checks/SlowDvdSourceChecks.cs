using Microsoft.Extensions.DependencyInjection;
using Starbase.Dvd;
using Starbase.Plugin.Modules.DvdPlayer.Import;
using Starbase.Plugin.Modules.DvdPlayer.Library;
using Starbase.Plugin.Modules.DvdPlayer.Playback;
using System.Text.Json;

internal static class SlowDvdSourceChecks
{
    private sealed record SlowFolder(string Root, ManualResetEventSlim Entered, ManualResetEventSlim Release)
        : DvdScanSource(Root, ".", "")
    {
        internal override DvdSourceStamp ReadStamp(IEnumerable<TitleSet>? titleSets = null)
        {
            Entered.Set();
            if (!Release.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Slow folder was never released.");
            return base.ReadStamp(titleSets);
        }
    }

    private sealed class Provider(DvdDisc folder, DvdDisc iso) : IDvdDiscProvider
    {
        public DvdDisc? Find(string id) => id == folder.DiscId ? folder : id == iso.DiscId ? iso : null;
    }

    internal static async Task Run(IServiceProvider services, DvdDisc iso, Guid user, JsonElement checkpoint)
    {
        var bookmarks = services.GetRequiredService<DvdBookmarkStore>();
        string root = Directory.CreateTempSubdirectory("slow-dvd-").FullName;
        Guid id = Guid.NewGuid(), session = Guid.NewGuid(), playback = Guid.NewGuid();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim(true);
        try
        {
            File.WriteAllText(Path.Combine(root, "VIDEO_TS.IFO"), "DVD");
            var location = new SlowFolder(root, entered, release);
            var stamp = location.ReadStamp();
            var manifest = JsonSerializer.SerializeToElement(new { disc = new { sourceBytes = stamp.Bytes } });
            var libraries = services.GetRequiredService<LibraryStore>();
            var libraryId = libraries.FindDisc(Guid.Parse(iso.DiscId))!.Value.Library.Id;
            libraries.Update(c => c.Libraries.Single(l => l.Id == libraryId).Discs.Add(new() { Id = id, RelativePath = root }));
            var folder = new DvdDisc(id.ToString(), "Slow folder", root, stamp.ModifiedUtc, true, "folder", manifest, _ => null)
            { Source = location, SourceFingerprint = stamp.Fingerprint };
            bookmarks.Claim(user, id, session, playback, false);
            if (!bookmarks.Save(user, folder, session, playback, checkpoint, true)) throw new Exception("Missing initial bookmark");

            async Task WhileBlocked(Func<bool> folderOperation, Action concurrent)
            {
                entered.Reset();
                release.Reset();
                Task<bool> pending = Task.Run(folderOperation);
                try
                {
                    var completed = ((IAsyncResult)pending).AsyncWaitHandle;
                    int first = WaitHandle.WaitAny([entered.WaitHandle, completed], TimeSpan.FromSeconds(5));
                    if (first == WaitHandle.WaitTimeout) throw new TimeoutException("Folder operation did not reach source validation");
                    if (first == 1) throw new Exception($"Folder operation returned {await pending} before source validation");
                    await Task.Run(concurrent).WaitAsync(TimeSpan.FromSeconds(5));
                }
                finally { release.Set(); await pending; }
                if (pending.Result) throw new Exception("Blocked operation used stale state");
            }

            await WhileBlocked(() => bookmarks.Save(user, folder, session, playback, checkpoint, true), () =>
            {
                bookmarks.Load(user, iso);
                bookmarks.Release(user, id, session);
            });
            await WhileBlocked(() => bookmarks.Load(user, folder).HasValue, () =>
            {
                bookmarks.Load(user, iso);
                bookmarks.Clear(user, id);
            });

            // A changed timestamp ends both startups after validation, before launching a native process.
            var changedIso = new DvdDisc(iso.DiscId, iso.Name, iso.SourcePath, iso.SourceModifiedUtc.AddDays(-1),
                true, iso.Generation, iso.Manifest, _ => null);
            var changedFolder = new DvdDisc(folder.DiscId, folder.Name, root, stamp.ModifiedUtc.AddDays(-1),
                true, folder.Generation, manifest, _ => null) { Source = location, SourceFingerprint = stamp.Fingerprint };
            var settings = new DvdPlaybackSettings { HelperPath = Environment.ProcessPath!, FfmpegPath = Environment.ProcessPath! };
            using var manager = ActivatorUtilities.CreateInstance<DvdSessionManager>(services, new Provider(changedFolder, changedIso), new DvdPlaybackSource(settings));
            bool Start(DvdDisc disc)
            {
                try { manager.Start("slow-share-test", disc.DiscId, Guid.NewGuid()); return true; }
                catch (PlaybackException e) when (e.Code == "source-changed") { return false; }
            }
            await WhileBlocked(() => Start(changedFolder), () =>
            {
                if (Start(changedIso)) throw new Exception("Accepted changed ISO");
            });
            Console.WriteLine("PASS blocked folder validation permits independent ISO startup and bookmarks, and honors concurrent release and clear");
        }
        finally { release.Set(); bookmarks.Clear(user, id); Directory.Delete(root, recursive: true); }
    }
}
