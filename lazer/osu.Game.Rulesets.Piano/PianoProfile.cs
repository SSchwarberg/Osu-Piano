using System;
using System.Linq;
using System.Collections.Generic;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using System.Text.Json.Serialization;

namespace osu.Game.Rulesets.Piano;

[JsonConverter(typeof(JsonStringEnumConverter<PianoLayout>))]
public enum PianoLayout { Rectangles, Circles, Midi, OwnSkin }

[JsonConverter(typeof(JsonStringEnumConverter<PianoPedalMode>))]
public enum PianoPedalMode { Off, Free, Guide }

public sealed record PianoKey(int Pitch, string Input, string? Alternate = null)
{
    internal static string DisplayInput(string? input, ReadableKeyCombinationProvider names) =>
        string.IsNullOrEmpty(input) ? "(None)" : names.GetReadableString(new KeyCombination(Enum.Parse<InputKey>(input)));

    internal IEnumerable<string> Inputs()
    {
        yield return Input;
        if (Alternate != null) yield return Alternate;
    }
}

public sealed record PianoProfile(Guid Id, string Name, PianoKey[] Keys, bool? MidiPresetLayout = null, PianoLayout CustomLayout = PianoLayout.Rectangles)
{
    public PianoPedalMode Pedal { get; init; }
    public string? PedalKey { get; init; } = nameof(InputKey.Space);

    internal bool UsesInput(string input) => Keys.Any(k => k.Input == input || k.Alternate == input);

    private static readonly string[] names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    [JsonIgnore]
    public int[] Notes => Keys.Select(k => k.Pitch).ToArray();

    internal static string PitchClassName(int pitch) => names[pitch % 12];

    public static string NoteName(int pitch) => PitchClassName(pitch) + (pitch / 12 - 1);

    public static int ParsePitch(string text)
    {
        for (int i = 21; i <= 108; i++)
            if (NoteName(i).Equals(text.Trim(), StringComparison.OrdinalIgnoreCase) || i.ToString() == text.Trim())
                return i;
        throw new ArgumentException("Enter a note from A0 to C8, or a MIDI number from 21 to 108.");
    }

    internal static readonly int[] PresetSizes = [25, 37, 49, 61, 88];

    internal static int FirstMidiPitch(int size) => size switch
        {
            25 or 37 => 48, // C3
            49 or 61 => 36, // C2
            32 => 41,       // F2
            73 or 76 => 28, // E1
            88 => 21,       // A0
            >= 1 and <= 88 => PianoConverter.FallbackFirst(size),
            _ => throw new ArgumentOutOfRangeException(nameof(size))
        };

    public static PianoKey[] MidiPreset(int size)
    {
        int first = FirstMidiPitch(size);
        return MidiRange(first, first + size - 1);
    }

    [JsonIgnore]
    public bool IsMidiPreset => MidiPresetLayout ?? (PresetSizes.Contains(Keys.Length) &&
        Keys.Select((k, i) => k.Pitch == Keys[0].Pitch + i && k.Input == "Midi" + NoteName(k.Pitch).Replace("#", "Sharp")).All(v => v));

    [JsonIgnore]
    public PianoLayout Layout => IsMidiPreset ? PianoLayout.Midi : CustomLayout;

    internal static int FirstRightLane(int keyCount, bool middleKeyOnRight = true) => (keyCount + (middleKeyOnRight ? 0 : 1)) / 2;

    internal bool StartsOctave(int lane) => Layout == PianoLayout.Midi && lane > 0 && Keys[lane].Pitch / 12 != Keys[lane - 1].Pitch / 12;

    public static PianoKey[] MidiRange(int first, int last)
    {
        if (first is < 21 or > 108 || last is < 21 or > 108)
            throw new ArgumentOutOfRangeException(nameof(first));
        return Enumerable.Range(Math.Min(first, last), Math.Abs(last - first) + 1)
            .Select(p => new PianoKey(p, "Midi" + NoteName(p).Replace("#", "Sharp"))).ToArray();
    }

    public void Validate()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Name) || Keys == null || Keys.Length is < 1 or > 88)
            throw new ArgumentException("Give the profile a name and add between 1 and 88 keys.");
        if (Keys.Any(k => k == null || k.Pitch is < 21 or > 108 || string.IsNullOrWhiteSpace(k.Input)))
            throw new ArgumentException("Each lane needs a piano note and an input.");
        var inputs = Keys.SelectMany(k => k.Inputs()).ToArray();
        if (!Enum.IsDefined(CustomLayout) || inputs.Any(k => !Enum.TryParse<InputKey>(k, out var key) || !Enum.IsDefined(key) || key == InputKey.None))
            throw new ArgumentException("Unknown piano layout or input.");
        if (!Enum.IsDefined(Pedal) || (PedalKey != null && (!Enum.TryParse<InputKey>(PedalKey, out var pedalKey)
            || !Enum.IsDefined(pedalKey) || pedalKey == InputKey.None)))
            throw new ArgumentException("Unknown sustain pedal mode or key.");
        if (Pedal != PianoPedalMode.Off && PedalKey != null && UsesInput(PedalKey))
            throw new ArgumentException("Choose a sustain key that is not assigned to a note.");
        if (inputs.Distinct().Count() != inputs.Length || Notes.Distinct().Count() != Keys.Length)
            throw new ArgumentException("Each input and each piano note may appear only once per profile.");
    }

    private static readonly Guid homeRowId = new("a76f272d-510f-4752-9a84-fc760c24e3f6");
    private static readonly PianoKey[] originalHomeRow = [new(60, "D"), new(62, "F"), new(64, "J"), new(65, "K")];

    public static PianoProfile Default => new(homeRowId, "25-key MIDI", MidiPreset(25), true);

    private static readonly string[] computerInputs =
    [
        "Z", "S", "X", "D", "C", "V", "G", "B", "H", "N", "J", "M",                 // C3–B3
        "Q", "Number2", "W", "Number3", "E", "R", "Number5", "T", "Number6", "Y", "Number7", "U", "I" // C4–C5
    ];

    internal static PianoProfile ComputerKeyboard => new(new Guid("9bfdb0ed-9b9c-4375-87fc-614d04485462"), "Computer keyboard",
        computerInputs.Select((input, index) => new PianoKey(48 + index, input)).ToArray(), false);

    internal PianoProfile UpgradeStarter() =>
        Id == homeRowId && Name == "Home row" && CustomLayout == PianoLayout.Rectangles &&
        ((MidiPresetLayout == null && Keys.SequenceEqual(originalHomeRow)) || (IsMidiPreset && Keys.SequenceEqual(MidiPreset(25)))) ? Default : this;
}

public sealed record PianoLibrary(Guid Active, PianoProfile[] Profiles)
{
    public bool ComputerStarterAdded { get; init; }
    // Older DLLs read this field. Online permission now lives outside keyboard profiles.
    public bool OfflineMode { get; init; } = true;
    public bool ShowAutoplayKeys { get; init; } = true;
    public bool LeftSidebarCollapsed { get; init; }
    public bool RightSidebarCollapsed { get; init; }
    public int StrikeVolumePercent { get; init; } = 100;

    [JsonIgnore]
    public PianoProfile Selected => Profiles.First(p => p.Id == Active);

    internal PianoProfile ForKeyCount(int columns)
    {
        var active = Selected;
        if (active.Keys.Length == columns) return active;
        var exact = Profiles.FirstOrDefault(p => p.Keys.Length == columns);
        if (exact != null) return exact;
        if (active.Keys.Length >= columns) return active;
        return Profiles.FirstOrDefault(p => p.Keys.Length >= columns) ?? active;
    }

    public static PianoLibrary Default => new(PianoProfile.ComputerKeyboard.Id, [PianoProfile.ComputerKeyboard, PianoProfile.Default]) { ComputerStarterAdded = true };

    internal PianoLibrary UpgradeStarters()
    {
        if (ComputerStarterAdded) return this;
        var profiles = Profiles.Select(p => p.UpgradeStarter()).ToArray();
        var computer = PianoProfile.ComputerKeyboard;
        if (profiles.All(p => p.Id != computer.Id))
            profiles = [.. profiles, computer];
        return this with { Profiles = profiles, ComputerStarterAdded = true };
    }

    public void Validate()
    {
        if (Profiles == null || Profiles.Length == 0 || Profiles.Any(p => p == null) ||
            Profiles.Select(p => p.Id).Distinct().Count() != Profiles.Length || !Profiles.Any(p => p.Id == Active))
            throw new ArgumentException("Invalid piano profile library.");
        foreach (var profile in Profiles)
            profile.Validate();
    }
}
