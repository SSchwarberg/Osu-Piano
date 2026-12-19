using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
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

    private bool registered;

    public IEnumerable<string> HandledExtensions => [".zip", .. beatmaps.HandledExtensions];

    protected override void LoadComplete()
    {
        base.LoadComplete();
        // File drops go to every matching handler. Register one dispatcher so
        // lazer cannot consume an OSZ while Piano is still updating the same set.
        game.UnregisterImportHandler(beatmaps);
        game.RegisterImportHandler(this);
        registered = true;
    }

    protected override void Dispose(bool isDisposing)
    {
        if (isDisposing && registered)
        {
            registered = false;
            game.UnregisterImportHandler(this);
            game.RegisterImportHandler(beatmaps);
        }
        base.Dispose(isDisposing);
    }

    public Task Import(params string[] paths) => Dispatch(paths, importPiano, beatmaps.Import);

    internal static async Task Dispatch(string[] paths, Func<string, Task> piano, Func<string[], Task> standard)
    {
        var other = new List<string>();
        foreach (string path in paths.Distinct(StringComparer.Ordinal))
        {
            if (PianoImport.IsZip(path) || isPianoSet(path))
                await piano(path).ConfigureAwait(false);
            else
                other.Add(path);
        }
        if (other.Count > 0) await standard(other.ToArray()).ConfigureAwait(false);
    }

    private static bool isPianoSet(string path)
    {
        if (!Path.GetExtension(path).Equals(".osz", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var charts = archive.Entries.Where(e => e.FullName == e.Name && Path.GetExtension(e.Name).Equals(".osu", StringComparison.OrdinalIgnoreCase));
            return charts.Any() && charts.All(PianoImport.IsPianoEntry);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            // Let the standard importer handle other supported archive formats and report unreadable files.
            return false;
        }
    }

    private async Task importPiano(string path)
    {
        try
        {
            bool notifySummary = true;
            string result = await PianoImport.Run(path, beatmaps, realm, storage, set =>
            {
                if (PianoImport.IsZip(path)) return;
                PianoImport.NotifyImported(beatmaps, game, set);
                notifySummary = false;
            }).ConfigureAwait(false);
            if (notifySummary) notify(result);
        }
        catch (Exception ex)
        {
            notify(PianoFolderDrop.DescribeFailure(ex));
        }
    }

    public async Task Import(ImportTask[] tasks, ImportParameters parameters = default)
    {
        // API and download tasks are single-dispatch. Preserve their original
        // streams, import parameters and batching.
        var standard = tasks.Where(t => !PianoImport.IsZip(t.Path)).ToArray();
        if (standard.Length > 0) await beatmaps.Import(standard, parameters).ConfigureAwait(false);
        foreach (var task in tasks.Where(t => PianoImport.IsZip(t.Path)))
        {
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
