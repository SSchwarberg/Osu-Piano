using System;
using System.Collections.Generic;
using System.IO;
using osu.Framework.Platform;
using osu.Framework.Extensions;
using osu.Game.Overlays;
using osu.Game.Overlays.Settings;
using osu.Game.Overlays.Notifications;
using osu.Game.Graphics.UserInterfaceV2;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Logging;
using osu.Framework.Input.Events;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Extensions;
using osu.Game.Graphics.Sprites;
using osuTK.Graphics;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoFolderDrop : FillFlowContainer
#if !PIANO_STANDALONE
    , IFolderDropTarget
#endif
{
    private readonly OsuSpriteText caption = new() { RelativeSizeAxes = Axes.X, AllowMultiline = true };
    private static readonly Color4 idleColour = new(60, 55, 70, 255);
    private static readonly Color4 hoverColour = new(72, 84, 108, 255);
    private readonly Box background = new() { RelativeSizeAxes = Axes.Both, Colour = idleColour };
    private bool importing;
    private readonly Queue<string> pending = new();
    public override bool HandlePositionalInput => true;

    [Resolved]
    private BeatmapManager beatmaps { get; set; } = null!;

    [Resolved]
    private RealmAccess realm { get; set; } = null!;

    [Resolved]
    private Storage storage { get; set; } = null!;

    [Resolved]
    private OsuGame game { get; set; } = null!;

    public PianoFolderDrop()
    {
        RelativeSizeAxes = Axes.X;
        AutoSizeAxes = Axes.Y;
        Masking = true;
        CornerRadius = 6;
        caption.Padding = new MarginPadding(12);
#if PIANO_STANDALONE
        caption.Text = "Drop a BMSON (24K, 48K), MusicXML or Pro Keys folder anywhere in the window while these piano settings are open. You can also drop song ZIPs into lazer.";
#else
        caption.Text = "Drop a BMSON (24K, 48K), MusicXML or Pro Keys song folder or example pack here. You can also drop song ZIPs into lazer.";
#endif
        Direction = FillDirection.Vertical;
        var choose = new RoundedButton { Text = "Import song folder…", RelativeSizeAxes = Axes.X, Height = 36 };
        choose.Action = () =>
        {
            if (picker == null)
            {
                picker = new OsuDirectorySelector { RelativeSizeAxes = Axes.X, Height = 220 };
                var confirm = new RoundedButton { Text = "Import selected folder", RelativeSizeAxes = Axes.X, Height = 32 };
                picker.CurrentPath.BindValueChanged(e =>
                {
                    confirm.Text = e.NewValue == null ? "Select a folder" : $"Import {e.NewValue.Name}";
                    confirm.Enabled.Value = e.NewValue != null;
                }, true);
                confirm.Action = () =>
                {
                    if (picker.CurrentPath.Value is not { } folder) return;
                    HandleFolderDrop(folder.FullName);
                    closePicker();
                };
                pickerPanel = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Direction = FillDirection.Vertical,
                    Children = [picker, confirm]
                };
                Add(pickerPanel);
            }
            else closePicker();
        };
        Children = [choose, new Container
        {
            RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y,
            Children = [background, caption]
        }];
    }

    protected override bool OnHover(HoverEvent e)
    {
        if (!importing) background.FadeColour(hoverColour, 120);
        return base.OnHover(e);
    }

    protected override void OnHoverLost(HoverLostEvent e)
    {
        if (!importing) background.FadeColour(idleColour, 120);
        base.OnHoverLost(e);
    }

    private OsuDirectorySelector? picker;
    private FillFlowContainer? pickerPanel;

    private void closePicker()
    {
        pickerPanel?.Expire();
        pickerPanel = null;
        picker = null;
    }

#if PIANO_STANDALONE
    [Resolved]
    private GameHost host { get; set; } = null!;

    protected override void LoadComplete()
    {
        base.LoadComplete();
        if (host.Window != null) host.Window.DragDrop += onDrop;
    }

    private void onDrop(string path) => host.UpdateThread.Scheduler.Add(() =>
    {
        if (IsDisposed || !IsAlive) return;
        var panel = this.FindClosestParent<SettingsPanel>();
        if (panel?.State.Value != Visibility.Visible) return;
        // The OS can deliver a drop without sending a preceding in-game mouse move.
        // Accept it anywhere while this settings section is selected or the import field is on screen.
        if (panel.CurrentSection.Value != this.FindClosestParent<SettingsSection>() &&
            (!ScreenSpaceDrawQuad.AABBFloat.IntersectsWith(panel.SectionsContainer.ScreenSpaceDrawQuad.AABBFloat) || DrawColourInfo.Colour.MaxAlpha <= 0)) return;
        if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile) path = uri.LocalPath;
        if (Directory.Exists(path)) HandleFolderDrop(path);
        else if (PianoSong.IsChartFile(path) && Path.GetDirectoryName(path) is { } parent)
            HandleFolderDrop(parent);
    });

    protected override void Dispose(bool isDisposing)
    {
        if (host?.Window != null) host.Window.DragDrop -= onDrop;
        base.Dispose(isDisposing);
    }
#endif

    public bool HandleFolderDrop(string path)
    {
        Logger.Log($"Piano import queued: {path}");
        pending.Enqueue(path);
        if (!importing) startNext();
        return true;
    }

    private void startNext()
    {
        string path = pending.Dequeue();
        importing = true;
        background.FadeColour(new Color4(58, 90, 110, 255), 100);
        caption.Text = $"Checking {Path.GetFileName(path)}…";
        _ = import(path);
    }

    private async Task import(string path)
    {
        bool anyImported = false;
        string result;
        try
        {
            result = await PianoImport.Run(path, beatmaps, realm, storage, set =>
            {
                anyImported = true;
                PianoImport.NotifyImported(beatmaps, game, set);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result = DescribeFailure(ex);
        }
        Schedule(() =>
        {
            if (pending.Count > 0)
            {
                startNext();
                return;
            }
            if (anyImported)
                background.FadeColour(new Color4(43, 118, 91, 255), 100).Delay(550).FadeColour(IsHovered ? hoverColour : idleColour, 240);
            else
                background.FadeColour(IsHovered ? hoverColour : idleColour, 150);
            importing = false;
            caption.Text = result;
        });
    }

    internal static string DescribeFailure(Exception ex)
    {
        Logger.Log($"Piano import skipped: {ex}", level: LogLevel.Verbose);
        return ex switch
        {
            InvalidDataException => ex.Message,
            UnauthorizedAccessException => "This folder could not be read.",
            FileNotFoundException => "A chart or audio file is missing.",
            IOException => "The chart or its audio could not be read.",
            _ => "Could not import this song. Check its chart and audio files."
        };
    }
}
