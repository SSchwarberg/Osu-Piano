#if !PIANO_STANDALONE
using System;
using System.ComponentModel;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays;
using osu.Game.Overlays.Notifications;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Screens.Edit;
using osu.Game.Screens.Edit.Setup;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoDifficultySection : DifficultySection
{
    protected override bool ShowCircleSize => false;

    private enum HitSound
    {
        [Description("Regular hitsounds")]
        Regular,
        Piano,
        Marimba,
        Celesta,
        Tines,
        Pluck
    }

    [BackgroundDependencyLoader]
    private void load(Editor editor, IDialogOverlay dialogs, INotificationOverlay notifications)
    {
        var chart = (PianoBeatmap)Beatmap.PlayableBeatmap;
        var count = new BindableInt(chart.TotalColumns) { MinValue = 1, MaxValue = 88 };
        var slider = new FormSliderBar<int>
        {
            Caption = "Key count",
            HintText = "Shrinking the keyboard fits notes into the remaining lanes.",
            Current = count,
            KeyboardStep = 1,
            TransferValueOnCommit = true,
            TabbableContentContainer = this
        };
        Add(slider);

        var selectedSound = chart.LiveTone switch
        {
            null => HitSound.Regular,
            "" => HitSound.Piano,
            var tone => Enum.Parse<HitSound>(tone, ignoreCase: true)
        };
        var sound = new FormEnumDropdown<HitSound> { Caption = "Hit sounds" };
        sound.Current.Value = selectedSound;
        Add(sound);

        // Setup remains alive across compose edits. Check the currently occupied lanes on each commit.
        count.BindValueChanged(change =>
        {
            if (change.NewValue == chart.TotalColumns) return;
            count.Value = chart.TotalColumns;
            var previous = chart.HitObjects.Select(n => n.Column).ToArray();
            var lanes = PianoBeatmap.FitLanes(chart, change.NewValue);
            if (lanes == null)
            {
                notifications.Post(new SimpleErrorNotification { Text = $"Overlapping notes need more than {change.NewValue} keys." });
                return;
            }

            void resize(int keys, int[] columns)
            {
                for (int i = 0; i < columns.Length; i++)
                    chart.HitObjects[i].Column = columns[i];
                Beatmap.Difficulty.CircleSize = keys;
            }
            confirm(() => resize(change.NewValue, lanes), () => resize(change.OldValue, previous));
        });
        sound.Current.BindValueChanged(change =>
        {
            if (change.NewValue == selectedSound) return;
            sound.Current.Value = change.OldValue;
            string? previous = chart.KeyboardSound;
            confirm(() => chart.KeyboardSound = change.NewValue.ToString().ToLowerInvariant(), () => chart.KeyboardSound = previous);
        });

        void confirm(Action apply, Action revert)
        {
            dialogs.Push(new SaveAndReloadEditorDialog(async () =>
            {
                apply();
                if (!await editor.SaveAndReload(withDialog: false))
                    revert();
            }, () => { }));
        }
    }
}
#endif
