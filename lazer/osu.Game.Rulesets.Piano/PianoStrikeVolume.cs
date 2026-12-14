using System;
using System.IO;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Logging;
using osu.Game.Overlays.Settings;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoStrikeVolume : SettingsSlider<int>
{
    private readonly BindableInt level = new(100) { MinValue = 0, MaxValue = 150 };

    [BackgroundDependencyLoader]
    private void load()
    {
        LabelText = "Piano strike volume (MusicXML imports only, %)";
        level.Value = PianoProfiles.Current.StrikeVolumePercent;
        Current = level;
        TransferValueOnCommit = true;
        KeyboardStep = 1;
        level.BindValueChanged(change =>
        {
            try { PianoProfiles.Save(PianoProfiles.Current with { StrikeVolumePercent = change.NewValue }); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Logger.Error(e, "Could not save piano strike volume.");
            }
        });
    }
}
