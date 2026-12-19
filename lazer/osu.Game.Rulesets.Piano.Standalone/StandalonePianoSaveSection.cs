#if PIANO_STANDALONE
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Formats;
using osu.Game.Database;
using osu.Game.Extensions;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays;
using osu.Game.Overlays.Dialog;
using osu.Game.Overlays.Notifications;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Mania.Edit;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Screens.Edit;
using osu.Game.Screens.Edit.Components.Menus;
using osu.Game.Screens.Edit.Setup;
using osu.Game.Skinning;
using osu.Game.Storyboards;

namespace osu.Game.Rulesets.Piano;

internal partial class StandalonePianoDifficultySection : DifficultySection
{
    protected override void LoadComplete()
    {
        base.LoadComplete();
        foreach (var control in Children.OfType<FormSliderBar<float>>())
        {
            if (control.Caption.Equals(osu.Game.Resources.Localisation.Web.BeatmapsetsStrings.ShowStatsCs))
                control.Hide();
        }
    }
}

// Stock lazer only enables its built-in encoder for the four legacy rulesets.
internal partial class StandalonePianoSaveSection : SetupSection
{
    public override LocalisableString Title => "Piano difficulty";

    private static readonly ConditionalWeakTable<EditorBeatmap, Session> sessions = new();

    private sealed class Session
    {
        public string? Sound;
        public PianoSaveCommands? Commands;
    }

    private readonly FormSliderBar<int> count = new() { Caption = "Key count", KeyboardStep = 1, TransferValueOnCommit = true };
    private readonly FormDropdown<string> sound = new() { Caption = "Hit sounds", Items = new[] { "Regular hitsounds", "Piano", "Marimba", "Celesta", "Tines", "Pluck" } };

    [BackgroundDependencyLoader]
    private void load()
    {
        var chart = (PianoBeatmap)Beatmap.PlayableBeatmap;
        var session = sessions.GetValue(Beatmap, static _ => new Session());
        count.Current = new BindableInt(chart.TotalColumns) { MinValue = 1, MaxValue = 88 };
        sound.Current.Value = session.Sound ?? defaultSound(chart);
        count.Current.ValueChanged += value =>
        {
            if (value.NewValue == chart.TotalColumns) return;
            count.Current.Value = chart.TotalColumns;
            session.Commands?.ConfirmResize(value.NewValue);
        };
        sound.Current.ValueChanged += value => session.Sound = value.NewValue;
        AddRange([count, sound]);
    }

    private static string defaultSound(PianoBeatmap chart) => chart.LiveTone switch
        {
            null => "Regular hitsounds",
            "" => "Piano",
            var tone => char.ToUpperInvariant(tone[0]) + tone[1..]
        };

    protected override void LoadComplete()
    {
        base.LoadComplete();
        Attach(this, Beatmap);
    }

    internal static void Attach(Drawable source, EditorBeatmap beatmap)
    {
        var editor = source.FindClosestParent<Editor>();
        if (editor == null) return;
        var session = sessions.GetValue(beatmap, static _ => new Session());
        if (session.Commands != null) return;

        // The top bar survives switches between Setup, Compose, Design and Timing.
        var menu = editor.ChildrenOfType<EditorMenuBar>().Single();
        var commands = new PianoSaveCommands(editor, beatmap, session, menu);
        ((Container)menu.Parent!).Add(commands);
        session.Commands = commands;
    }

    private partial class PianoSaveCommands(Editor editor, EditorBeatmap beatmap, Session session, EditorMenuBar menu)
        : Drawable, IKeyBindingHandler<PlatformAction>
    {
        [Resolved] private BeatmapManager beatmaps { get; set; } = null!;
        [Resolved] private INotificationOverlay notifications { get; set; } = null!;
        [Resolved] private IBindable<WorkingBeatmap> working { get; set; } = null!;
        [Resolved] private IDialogOverlay dialogs { get; set; } = null!;
        private PromptForSaveDialog? exitPrompt;
        private Guid? savedSet;
        private string? savedHash;
        private bool saving;

        protected override void LoadComplete()
        {
            base.LoadComplete();
            var item = menu.Items.SelectMany(group => group.Items).OfType<EditorMenuItem>()
                           .Single(i => i.Hotkey.PlatformAction == PlatformAction.Save);
            item.Action.Value = Save;
        }

        protected override void Update()
        {
            base.Update();
            var prompt = editor.IsCurrentScreen() ? dialogs.CurrentDialog as PromptForSaveDialog : null;
            if (prompt == exitPrompt) return;
            exitPrompt = prompt;
            if (prompt == null) return;

            var confirm = prompt.Buttons.OfType<PopupDialogOkButton>().Single();
            // The first save of a new draft lives in its own library set. Let the host
            // clean up its temporary draft only after that save has succeeded.
            var closeDraft = prompt.Buttons.OfType<PopupDialogDangerousButton>().Single().Action;
            confirm.Action = async () =>
            {
                if (await saveMap() != null && dialogs.CurrentDialog == prompt)
                    closeDraft();
            };
        }

        public bool OnPressed(KeyBindingPressEvent<PlatformAction> e)
        {
            if (e.Action != PlatformAction.Save) return false;
            if (!e.Repeat) Save();
            return true;
        }

        public void OnReleased(KeyBindingReleaseEvent<PlatformAction> e) { }

        public void Save() => _ = saveMap();

        public void ConfirmResize(int keys)
        {
            var prompt = new SaveAndReloadEditorDialog(() => { }, () => { });
            var confirm = prompt.Buttons.OfType<PopupDialogOkButton>().Single();
            confirm.Action = async () =>
            {
                if (saving) return;
                var saved = await saveMap(keys);
                if (dialogs.CurrentDialog != prompt) return;
                prompt.Hide();
                if (saved == null) return;
                editor.SwitchToDifficulty(saved);
                // Stock asks about closing a dirty editor or a temporary draft. This
                // particular switch already saved its contents in the target difficulty.
                if (dialogs.CurrentDialog is PromptForSaveDialog closeDraft)
                    closeDraft.PerformAction<PopupDialogDangerousButton>();
            };
            dialogs.Push(prompt);
        }

        private async Task<BeatmapInfo?> saveMap(int? keys = null)
        {
            if (saving || editor.MutationTracker.InProgress.Value) return null;
            saving = true;
            using var operation = editor.MutationTracker.BeginOperation();
            try
            {
                var info = beatmap.BeatmapInfo;
                var source = working.Value;
                string chartPath = info.Path ?? $"piano-{info.ID:N}.osu";
                var chart = (PianoBeatmap)beatmap.PlayableBeatmap;
                var content = Encode(chart, info, keys ?? chart.TotalColumns,
                    session.Sound ?? defaultSound(chart), beatmap.BeatmapSkin, beatmap.Storyboard);
                var files = source.BeatmapSetInfo.Files.Where(f => !string.Equals(f.Filename, chartPath, StringComparison.OrdinalIgnoreCase))
                                  .Select(f => (f.Filename, Path: f.File.GetStoragePath())).ToArray();
                Guid? target = savedSet ?? (info.Path == null ? null : source.BeatmapSetInfo.ID);
                string expectedHash = savedHash ?? source.BeatmapSetInfo.Hash;

                // A new editor draft is deleted by the host on exit. Import its first save
                // as an independent library set. Further saves update that same set.
                var result = await Task.Run(async () =>
                {
                    var folder = Directory.CreateTempSubdirectory("piano-editor-");
                    try
                    {
                        foreach (var file in files)
                        {
                            string destination = entryPath(folder.FullName, file.Filename);
                            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                            using var input = source.GetStream(file.Path) ?? throw new IOException($"Missing beatmap file: {file.Filename}");
                            using var output = File.Create(destination);
                            input.CopyTo(output);
                        }
                        string path = entryPath(folder.FullName, chartPath);
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        await File.WriteAllTextAsync(path, content).ConfigureAwait(false);

                        Live<BeatmapSetInfo>? imported;
                        if (target is Guid id)
                        {
                            var previous = beatmaps.QueryBeatmapSet(s => s.ID == id)?.PerformRead(s => s.Detach());
                            if (previous == null || previous.DeletePending || previous.Hash != expectedHash)
                                throw new InvalidOperationException("The saved set changed. Reopen it before saving again.");
                            imported = await beatmaps.ImportAsUpdate(new ProgressNotification(), new ImportTask(folder.FullName), previous).ConfigureAwait(false);
                        }
                        else
                            imported = await beatmaps.Import(new ImportTask(folder.FullName), new ImportParameters { ImportImmediately = true }).ConfigureAwait(false);
                        if (imported == null) throw new IOException("lazer could not import the saved chart.");
                        return imported.PerformRead(s =>
                        {
                            var difficulty = s.Beatmaps.SingleOrDefault(b => b.Path == chartPath && b.Ruleset.ShortName == "piano");
                            if (difficulty == null)
                                throw new InvalidDataException("The library did not recognise the saved piano difficulty.");
                            return (s.ID, s.Hash, Difficulty: difficulty.Detach());
                        });
                    }
                    finally
                    {
                        try { folder.Delete(true); }
                        catch (IOException ex) { Logger.Log($"Could not remove piano save directory: {ex.Message}"); }
                    }
                });
                savedSet = result.ID;
                savedHash = result.Hash;
                string message = $"Saved {info.Metadata.Title} [{info.DifficultyName}] to your song library.";
                notifications.Post(new SimpleNotification { Text = message });
                return result.Difficulty;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to save piano difficulty.");
                notifications.Post(new SimpleErrorNotification { Text = $"Piano save failed: {ex.Message}" });
                return null;
            }
            finally
            {
                saving = false;
            }
        }
    }

    private static string entryPath(string root, string filename)
    {
        var parts = filename.Replace('\\', '/').Split('/');
        if (Path.IsPathRooted(filename) || parts.Any(p => p is "" or "." or ".." || p.Contains(':')))
            throw new InvalidDataException($"Invalid beatmap filename: {filename}");
        return Path.Combine(root, Path.Combine(parts));
    }

    internal static string Encode(PianoBeatmap chart, BeatmapInfo info, int keys, string selection, ISkin? skin, Storyboard? storyboard)
    {
        // Encode a detached mania representation with the stock encoder, then
        // identify it with our native header so stock's mania key cap is never applied.
        var copy = (PianoBeatmap)chart.Clone();
        copy.BeatmapInfo = info.Clone();
        copy.BeatmapInfo.Ruleset = new ManiaRuleset().RulesetInfo;
        copy.Difficulty = chart.Difficulty.Clone();
        copy.HitObjects = chart.HitObjects.Select(note =>
        {
            ManiaHitObject clone = note is HoldNote hold ? new HoldNote { Duration = hold.Duration, NodeSamples = hold.NodeSamples } : new Note();
            clone.Column = note.Column - chart.DisplayColumnOffset;
            if (clone.Column < 0 || clone.Column >= chart.TotalColumns)
                throw new InvalidOperationException("A note falls outside the saved MusicXML pitch range.");
            clone.StartTime = note.StartTime;
            clone.Samples = note.Samples;
            return clone;
        }).ToList();
        var columns = PianoBeatmap.FitLanes(copy, keys) ?? throw new InvalidOperationException($"Overlapping notes need more than {keys} keys.");
        for (int i = 0; i < columns.Length; i++) copy.HitObjects[i].Column = columns[i];
        copy.Difficulty.CircleSize = keys;
        using var text = new StringWriter();
        new LegacyBeatmapEncoder(copy, skin, storyboard).Encode(text);
        using var reader = new StringReader(text.ToString());
        reader.ReadLine();
        string preset = selection == "Regular hitsounds" ? "regular" : selection.ToLowerInvariant();
        string body = reader.ReadToEnd();
        const string general = "[General]";
        int header = body.IndexOf(general, StringComparison.Ordinal);
        if (header < 0) throw new InvalidDataException("The encoder omitted the general settings.");
        return $"{PianoFileDecoder.Header}{keys}\n" + body.Insert(header + general.Length, $"\nPianoSound: {preset}" + string.Concat(chart.Backing.Select(n => $"\n{n}")));
    }
}
internal partial class StandalonePianoComposer(PianoRuleset ruleset) : ManiaHitObjectComposer(ruleset)
{
    protected override void LoadComplete()
    {
        base.LoadComplete();
        StandalonePianoSaveSection.Attach(this, EditorBeatmap);
    }
}
#endif
