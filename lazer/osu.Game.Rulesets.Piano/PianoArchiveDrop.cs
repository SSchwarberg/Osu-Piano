using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Overlays;
using osu.Game.Overlays.Notifications;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoArchiveDrop : Component, ICanAcceptFiles
{
    [Resolved] private OsuGame game { get; set; } = null!;
    [Resolved] private BeatmapManager beatmaps { get; set; } = null!;
    [Resolved] private RealmAccess realm { get; set; } = null!;
    [Resolved] private Storage storage { get; set; } = null!;
    [Resolved] private INotificationOverlay notifications { get; set; } = null!;

    public IEnumerable<string> HandledExtensions => [".zip", ".osz"];

    protected override void LoadComplete()
    {
        base.LoadComplete();
        game.RegisterImportHandler(this);
    }

    protected override void Dispose(bool isDisposing)
    {
        if (isDisposing && IsLoaded) game.UnregisterImportHandler(this);
        base.Dispose(isDisposing);
    }

    public async Task Import(params string[] paths)
    {
        foreach (var path in paths)
        {
            // lazer also dispatches filesystem .osz drops to its normal importer. Reconcile
            // known Piano revisions first. The host can then recognise the identical set.
            bool zip = PianoImport.IsZip(path);
            try
            {
                string result = await PianoImport.Run(path, beatmaps, realm, storage, _ => { }, revisionsOnly: !zip).ConfigureAwait(false);
                if (zip) notify(result);
            }
            catch (Exception ex)
            {
                if (zip) notify(PianoFolderDrop.DescribeFailure(ex));
            }
        }
    }

    public async Task Import(ImportTask[] tasks, ImportParameters parameters = default)
    {
        foreach (var task in tasks)
        {
            if (!PianoImport.IsZip(task.Path))
            {
                // API and download tasks are single-dispatch and belong to lazer.
                await beatmaps.Import([task], parameters).ConfigureAwait(false);
                continue;
            }
            if (task.Stream == null) await Import(task.Path).ConfigureAwait(false);
            else
            {
                var temp = Directory.CreateTempSubdirectory("piano-drop-");
                try
                {
                    string file = Path.Combine(temp.FullName, Path.GetFileName(task.Path));
                    using (var output = File.Create(file)) await task.Stream.CopyToAsync(output).ConfigureAwait(false);
                    await Import(file).ConfigureAwait(false);
                }
                finally { temp.Delete(true); }
            }
        }
    }

    private void notify(string text) => Schedule(() => notifications.Post(new SimpleNotification { Text = text }));
}
