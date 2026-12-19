using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Game.Beatmaps;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Overlays.Settings;
using osuTK.Input;

namespace osu.Game.Rulesets.Piano;

internal partial class PianoSettings : SettingsSubsection
{
    internal bool Embedded { get; init; }
    protected override Drawable CreateHeader() => Embedded ? Drawable.Empty() : base.CreateHeader();
    protected override LocalisableString Header => "Key profiles";
    public override IEnumerable<LocalisableString> FilterTerms => [Header, "osu!piano", "MIDI keyboard", "Key bindings", "Sustain pedal", "Pedal Guide"];

    private const int pageSize = 6;
    private readonly FillFlowContainer body = flow();
    private readonly FillFlowContainer actions = flow();
    private string editorHint = "";
    private readonly OsuSpriteText status = new() { RelativeSizeAxes = Axes.X, AllowMultiline = true, Colour = mint };
    private OsuSpriteText? seriesPrompt;
    private PianoProfile draft = PianoProfile.Default;
    private PianoProfile? original;
    private PianoKey[]? alternateKeys;
    private bool menuOpen;
    private int page;

    private enum Capture { None, Binding, Alternate, Series, Pedal, Lowest, RangeStart, RangeEnd }
    [Resolved]
    private ReadableKeyCombinationProvider readableKeys { get; set; } = null!;

    [Resolved(canBeNull: true)]
    private BeatmapDifficultyCache? difficultyCache { get; set; }

    [Resolved(canBeNull: true)]
    private Bindable<RulesetInfo>? currentRuleset { get; set; }

    private Capture capture;
    private int captureIndex;
    private int rangeStart;
    private readonly List<PianoKey> series = [];
    public override bool AcceptsFocus => capture != Capture.None;

    private bool dirty => original == null || draft.Name != original.Name || draft.IsMidiPreset != original.IsMidiPreset || draft.CustomLayout != original.CustomLayout ||
                          draft.Pedal != original.Pedal || draft.PedalKey != original.PedalKey || !draft.Keys.SequenceEqual(original.Keys);

    [BackgroundDependencyLoader]
    private void load()
    {
        FlowContent.Padding = new MarginPadding { Horizontal = 8 };
        Add(body);
        Add(status);
        Add(actions);
        showLibrary();
    }

    private void message(string value)
    {
        if (seriesPrompt != null)
        {
            bool assigning = capture == Capture.Series;
            seriesPrompt.Text = assigning ? value : "";
            seriesPrompt.Alpha = assigning ? 1 : 0;
            if (assigning)
            {
                status.Hide();
                return;
            }
        }
        if (value.Length == 0) value = editorHint;
        status.Text = value;
        status.Alpha = value.Length == 0 ? 0 : 1;
    }

    private void clear()
    {
        capture = Capture.None;
        seriesPrompt = null;
        body.Clear();
        actions.Clear();
        editorHint = "";
        message("");
    }

    private void showLibrary()
    {
        clear();
        original = null;
        var library = PianoProfiles.Current;
        var list = flow();
        list.Add(row(32, (0.59f, label("Profiles", 17, bold: true)),
            (0.41f, primary("+ New profile", () => edit(null)))));
        list.Add(new ProfileList(library, edit, saveOrder));
        body.Add(card(list));
        addPreview(library.Selected);

    }

    private void saveOrder(Guid[] order)
    {
        var library = PianoProfiles.Current;
        var profiles = library.Profiles.ToDictionary(p => p.Id);
        if (order.Length != profiles.Count || !order.All(profiles.ContainsKey))
        {
            showLibrary();
            return;
        }
        if (library.Profiles.Select(p => p.Id).SequenceEqual(order)) return;
        try
        {
            PianoProfiles.Save(library with { Profiles = order.Select(id => profiles[id]).ToArray() });
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            showLibrary();
            message(error.Message);
        }
    }

    private void addPreview(PianoProfile profile)
    {
        var view = flow(4);
        view.Add(label("Layout preview", 13, muted, true));
        if (!profile.IsMidiPreset)
            profile = profile with { Keys = profile.Keys.Where(key => key.Input.Length > 0).ToArray() };
        string detail = profile.IsMidiPreset
            ? $"{PianoProfile.NoteName(profile.Keys.Min(k => k.Pitch))} – {PianoProfile.NoteName(profile.Keys.Max(k => k.Pitch))}"
            : profile.Layout == PianoLayout.Midi ? "Custom MIDI" : layoutName(profile.Layout);
        view.Add(label($"{profile.Keys.Length} keys   ·   {detail}"));
        if (profile.Keys.Length > 0) view.Add(preview(profile));
        body.Add(card(view));
    }

    private void edit(PianoProfile? profile)
    {
        original = profile;
        draft = profile == null ? PianoProfile.Default with { Id = Guid.NewGuid(), Name = "New profile" } : profile with { MidiPresetLayout = profile.IsMidiPreset };
        alternateKeys = null;
        menuOpen = false;
        page = 0;
        if (profile == null) rename();
        else showEditor();
    }

    private void showEditor()
    {
        clear();
        body.Add(row(30, (0.46f, button("‹  Profiles", back)), (0.54f, label("Profile editor", 14, muted))));
        var main = flow();
        var title = label(draft.Name, 21, bold: true);
        title.RelativeSizeAxes = Axes.X;
        main.Add(row(34, (0.86f, title), (0.14f, button("•••", () => { menuOpen = !menuOpen; showEditor(); }))));
        if (menuOpen)
        {
            var renameButton = button("Rename profile", rename);
            if (original == null) main.Add(renameButton);
            else main.Add(row(30, (0.5f, renameButton), (0.5f, button("Delete profile…", confirmDelete))));
        }

        bool midi = draft.IsMidiPreset;
        main.Add(row(32, (0.5f, button("Custom keys", () => selectMode(false), !midi)),
            (0.5f, button("MIDI keyboard", () => selectMode(true), midi))));
        if (midi) addMidi(main);
        else addCustom(main);
        body.Add(card(main));
        addPedal();
        addPreview(draft);
        int assigned = draft.Keys.Count(key => key.Input.Length > 0);
        if (!midi && assigned < draft.Keys.Length)
        {
            editorHint = assigned == 0 ? "Bind at least one key to save this profile."
                : $"Saving uses the {assigned} assigned {(assigned == 1 ? "key" : "keys")} and skips empty rows.";
            message("");
        }

        bool active = PianoProfiles.Current.Active == draft.Id;
        if (dirty)
        {
            actions.Add(active
                ? row(32, (0.45f, button("Discard", showLibrary)), (0.55f, primary("Save changes", () => save(false))))
                : row(32, (0.28f, button("Discard", showLibrary)), (0.34f, button("Save only", () => save(false))),
                    (0.38f, primary("Save & use", () => save(true)))));
        }
        else if (active)
            actions.Add(label("●  Active in gameplay", 14, mint));
        else
            actions.Add(primary("Use profile", () => save(true)));
    }

    private void addPedal()
    {
        var group = flow();
        group.Add(label("Sustain pedal  ·  MIDI CC64", 16, bold: true));
        group.Add(row(32, (0.23f, mode("Off", PianoPedalMode.Off)), (0.31f, mode("Free play", PianoPedalMode.Free)),
            (0.46f, mode("Pedal Guide", PianoPedalMode.Guide))));
        if (draft.Pedal != PianoPedalMode.Off)
        {
            group.Add(label(draft.Pedal == PianoPedalMode.Guide ? "Follow optional cues. No score effect." : "Hold to sustain. No score effect.", 14, muted));
            group.Add(row(32, (0.34f, label("Pedal key", 15)), (0.33f, button(inputName(draft.PedalKey), () => listen(Capture.Pedal))),
                (0.33f, button("MIDI only", () => { draft = draft with { PedalKey = null }; showEditor(); }, draft.PedalKey == null))));
        }
        body.Add(card(group));

        ProfileButton mode(string name, PianoPedalMode option) => button(name, () =>
        {
            draft = draft with { Pedal = option, PedalKey = draft.PedalKey is string key && draft.UsesInput(key) ? null : draft.PedalKey };
            showEditor();
        }, draft.Pedal == option);
    }

    private void back()
    {
        if (dirty) confirm("Discard your unsaved changes?", "Discard changes", showLibrary);
        else showLibrary();
    }

    private void selectMode(bool midi)
    {
        if (draft.IsMidiPreset == midi) return;
        var previous = draft.Keys;
        draft = draft with
        {
            MidiPresetLayout = midi,
            Keys = alternateKeys ?? (midi ? PianoProfile.MidiPreset(PianoProfile.PresetSizes.Contains(previous.Length) ? previous.Length : 25) : previous)
        };
        alternateKeys = previous;
        page = 0;
        showEditor();
    }

    private void addMidi(FillFlowContainer main)
    {
        main.Add(label("Keyboard size", 15, muted, true));
        main.Add(row(32, PianoProfile.PresetSizes.Select(n => (0.2f, (Drawable)button(n.ToString(), () =>
        {
            if (n != draft.Keys.Length) replace(PianoProfile.MidiPreset(n));
        }, n == draft.Keys.Length))).ToArray()));
        main.Add(label("Lowest note", 15, muted, true));
        main.Add(row(32, (0.32f, button(PianoProfile.NoteName(draft.Keys[0].Pitch), () =>
            prompt("Lowest MIDI note", PianoProfile.NoteName(draft.Keys[0].Pitch), 5, value => transpose(PianoProfile.ParsePitch(value))))),
            (0.68f, button("Detect from keyboard", () => listen(Capture.Lowest)))));
    }

    private void transpose(int first)
    {
        int last = first + draft.Keys.Length - 1;
        if (last > 108) throw new ArgumentException("This keyboard range extends above C8. Choose a lower note.");
        replace(PianoProfile.MidiRange(first, last));
    }

    private void replace(PianoKey[] keys)
    {
        draft = draft with { Keys = keys };
        page = Math.Clamp(page, 0, (keys.Length - 1) / pageSize);
        showEditor();
    }

    private static string layoutName(PianoLayout layout) => layout switch
    {
        PianoLayout.Midi => "MIDI",
        PianoLayout.OwnSkin => "Own Skin",
        _ => layout.ToString()
    };

    private void addCustom(FillFlowContainer main)
    {
        main.Add(label("Gameplay layout", 15, muted, true));
        main.Add(row(32, new[] { PianoLayout.Circles, PianoLayout.Rectangles, PianoLayout.Midi, PianoLayout.OwnSkin }.Select(layout =>
            (0.25f, (Drawable)button(layoutName(layout), () =>
            {
                draft = draft with { CustomLayout = layout };
                showEditor();
            }, draft.CustomLayout == layout))).ToArray()));
        var count = new OsuTextBox { Text = draft.Keys.Length.ToString(), LengthLimit = 2, SelectAllOnFocus = true,
            RelativeSizeAxes = Axes.X, Height = 30, CommitOnFocusLost = true };
        count.OnCommit += (_, _) =>
        {
            if (!count.IsAlive) return;
            if (int.TryParse(count.Text, out int n) && n is >= 1 and <= 88)
            {
                if (n != draft.Keys.Length) resize(n);
            }
            else
            {
                count.Text = draft.Keys.Length.ToString();
                message("Choose a key count from 1 to 88.");
            }
        };
        main.Add(row(32, (0.54f, label("Number of keys · 1–88", 15, muted, true)),
            (0.13f, button("−", () => resize(draft.Keys.Length - 1))), (0.18f, count), (0.15f, button("+", () => resize(draft.Keys.Length + 1)))));
        main.Add(row(32, (0.5f, label("Key bindings", 17, bold: true)), (0.5f, button("Assign in order", () => listen(Capture.Series)))));
        seriesPrompt = new OsuSpriteText { RelativeSizeAxes = Axes.X, AllowMultiline = true, Colour = mint, Alpha = 0 };
        main.Add(seriesPrompt);
        main.Add(row(18, (0.50f, label("Key", 13, muted)), (0.25f, label("Primary", 13, muted)), (0.25f, label("Alternate", 13, muted))));
        foreach (int index in Enumerable.Range(page * pageSize, Math.Min(pageSize, draft.Keys.Length - page * pageSize)))
        {
            var key = draft.Keys[index];
            string primaryName = inputName(key.Input);
            var caption = new ProfileButton(key.Input.Length == 0 ? $"Lane {index + 1}" : primaryName, () => bindingDetails(index), control, leftAligned: true);
            var bindingRow = row(32, (0.50f, caption),
                (0.25f, new ProfileButton(primaryName, () => { captureIndex = index; listen(Capture.Binding); }, panel)),
                (0.25f, new ProfileButton(inputName(key.Alternate), () => { captureIndex = index; listen(Capture.Alternate); }, panel)));
            main.Add(new Container
            {
                RelativeSizeAxes = Axes.X, Height = 32, Masking = true, CornerRadius = 4,
                Children = new Drawable[] { new Box { RelativeSizeAxes = Axes.Both, Colour = control }, bindingRow }
            });
        }
        if (draft.Keys.Length > pageSize)
        {
            main.Add(row(30, (0.25f, button("‹", () => { page = Math.Max(0, page - 1); showEditor(); })),
                (0.5f, label($"  {page * pageSize + 1}–{Math.Min(draft.Keys.Length, (page + 1) * pageSize)} of {draft.Keys.Length}", 14, muted)),
                (0.25f, button("›", () => { page = Math.Min((draft.Keys.Length - 1) / pageSize, page + 1); showEditor(); }))));
        }
        main.Add(row(32, (0.45f, button("+ Add binding", () => resize(draft.Keys.Length + 1))),
            (0.55f, button("Learn MIDI range…", () => listen(Capture.RangeStart)))));
    }

    private string inputName(string? value) => PianoKey.DisplayInput(value, readableKeys);

    private void bindingDetails(int index)
    {
        clear();
        var key = draft.Keys[index];
        var group = flow();
        group.Add(label(inputName(key.Input), 18, bold: true));
        string pitch = PianoProfile.NoteName(key.Pitch);
        group.Add(button($"Keyboard position · {pitch}", () => prompt("Keyboard position", pitch, 5, value => changePitch(index, value))));
        if (key.Alternate != null)
            group.Add(button("Clear alternate", () => replace(draft.Keys.Select((k, i) => i == index ? k with { Alternate = null } : k).ToArray())));
        if (draft.Keys.Length > 1)
            group.Add(button("Remove binding", () => replace(draft.Keys.Where((_, i) => i != index).ToArray())));
        group.Add(button("Back", showEditor));
        body.Add(card(group));
    }

    private void resize(int count)
    {
        if (count is < 1 or > 88 || count == draft.Keys.Length) return;
        var keys = draft.Keys.Take(count).ToList();
        int pitch = keys.Max(k => k.Pitch);
        while (keys.Count < count)
        {
            pitch = pitch == 108 ? 21 : pitch + 1;
            if (keys.All(k => k.Pitch != pitch)) keys.Add(new PianoKey(pitch, ""));
        }
        var ordered = keys.OrderBy(k => k.Pitch).ToArray();
        page = Array.IndexOf(ordered, keys[^1]) / pageSize;
        replace(ordered);
    }

    private void changePitch(int index, string value)
    {
        int pitch = PianoProfile.ParsePitch(value);
        if (draft.Keys.Where((_, i) => i != index).Any(k => k.Pitch == pitch))
            throw new ArgumentException("That note already has a binding.");
        var ordered = draft.Keys.Select((key, i) => i == index ? key with { Pitch = pitch } : key).OrderBy(k => k.Pitch).ToArray();
        page = Array.FindIndex(ordered, k => k.Pitch == pitch) / pageSize;
        replace(ordered);
    }

    private void rename()
    {
        menuOpen = false;
        prompt("Profile name", draft.Name, 60, value =>
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Enter a profile name.");
            draft = draft with { Name = value.Trim() };
            showEditor();
        });
    }

    private void prompt(string caption, string initial, int limit, Action<string> apply)
    {
        clear();
        var group = flow();
        var field = new OsuTextBox { Text = initial, LengthLimit = limit, SelectAllOnFocus = true, CommitOnFocusLost = false, RelativeSizeAxes = Axes.X, Height = 33 };
        void commit()
        {
            try { apply(field.Text); }
            catch (ArgumentException error) { message(error.Message); }
        }
        field.OnCommit += (_, _) => commit();
        group.Add(label(caption, 18, bold: true));
        group.Add(field);
        group.Add(row(32, (0.5f, button("Cancel", showEditor)), (0.5f, primary("Apply", commit))));
        body.Add(card(group));
        Schedule(() => { if (field.IsPresent && field.IsLoaded) GetContainingFocusManager()?.ChangeFocus(field); });
    }

    private void confirm(string question, string action, Action accept)
    {
        clear();
        var group = flow();
        group.Add(new OsuSpriteText { Text = question, RelativeSizeAxes = Axes.X, AllowMultiline = true });
        group.Add(row(32, (0.4f, button("Cancel", showEditor)), (0.6f, primary(action, accept))));
        body.Add(card(group));
    }

    private void confirmDelete()
    {
        menuOpen = false;
        var library = PianoProfiles.Current;
        var remaining = library.Profiles.Where(p => p.Id != draft.Id).ToArray();
        bool reset = remaining.Length == 0;
        if (reset) remaining = PianoLibrary.Default.Profiles;
        Guid next = library.Active == draft.Id ? remaining[0].Id : library.Active;
        string detail = reset ? " Both starter profiles will be restored with Computer keyboard active." :
            next != library.Active ? $" “{remaining[0].Name}” will become active." : "";
        confirm($"Delete “{original!.Name}”?{detail}", "Delete profile", () => persist(library with { Active = next, Profiles = remaining }));
    }

    private void save(bool activate)
    {
        var library = PianoProfiles.Current;
        if (activate && !dirty)
        {
            persist(library with { Active = draft.Id });
            return;
        }
        var assigned = draft.Keys.Where(key => key.Input.Length > 0).OrderBy(key => key.Pitch).ToArray();
        if (assigned.Length == 0)
        {
            page = 0;
            showEditor();
            return;
        }
        var profile = draft with { Keys = assigned };
        var profiles = original == null ? library.Profiles.Append(profile).ToArray() :
            library.Profiles.Select(p => p.Id == profile.Id ? profile : p).ToArray();
        persist(library with { Active = activate ? profile.Id : library.Active, Profiles = profiles });
    }

    private void persist(PianoLibrary library)
    {
        try
        {
            var previous = PianoProfiles.Current.Selected;
            PianoProfiles.Save(library);
            if (previous != library.Selected)
            {
                // The host caches by map, ruleset and mods. Two profiles with the same size can use different inputs.
                difficultyCache?.Clear();
                if (currentRuleset?.Value.ShortName == "piano")
                    currentRuleset.TriggerChange();
            }
            showLibrary();
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException) { message(error.Message); }
    }

    private void listen(Capture mode)
    {
        capture = mode;
        if (mode == Capture.Series) { series.Clear(); captureIndex = 0; }
        capturePrompt();
        GetContainingFocusManager()?.ChangeFocus(this);
    }

    private void capturePrompt()
    {
        string prompt = capture switch
        {
            Capture.Pedal => "Press a computer key for sustain.",
            Capture.RangeStart or Capture.Lowest => "Play the lowest MIDI key.",
            Capture.RangeEnd => "Play the highest MIDI key.",
            Capture.Series => $"Bind {captureIndex + 1}/{draft.Keys.Length} · Press the key for lane {captureIndex + 1}.",
            _ => $"Press the {(capture == Capture.Alternate ? "alternate" : "primary")} input for lane {captureIndex + 1}."
        };
        message(prompt + "  Esc cancels.");
    }

    protected override void OnFocusLost(FocusLostEvent e)
    {
        base.OnFocusLost(e);
        if (capture == Capture.None) return;
        capture = Capture.None;
        message("");
    }

    protected override bool OnKeyDown(KeyDownEvent e)
    {
        if (!HasFocus || capture == Capture.None) return base.OnKeyDown(e);
        if (e.Repeat) return true;
        if (e.Key == Key.Escape) { capture = Capture.None; message(""); }
        else if (capture == Capture.Pedal)
        {
            var key = KeyCombination.FromKey(e.Key);
            if (key == InputKey.None || draft.UsesInput(key.ToString()))
                message("Choose a key that is not assigned to a note. Esc cancels.");
            else
            {
                draft = draft with { PedalKey = key.ToString() };
                showEditor();
            }
        }
        else if (capture is Capture.Binding or Capture.Alternate or Capture.Series) bind(KeyCombination.FromKey(e.Key));
        return true;
    }

    protected override bool OnMidiDown(MidiDownEvent e)
    {
        if (!HasFocus || capture == Capture.None) return base.OnMidiDown(e);
        if (capture == Capture.Pedal) return true;
        var input = KeyCombination.FromMidiKey(e.Key);
        int pitch = 21 + (int)input - (int)InputKey.MidiA0;
        if (pitch is < 21 or > 108) { message("Play a note between A0 and C8. Esc cancels."); return true; }
        switch (capture)
        {
            case Capture.Lowest:
                try { transpose(pitch); }
                catch (ArgumentException error) { message(error.Message + " Esc cancels."); }
                break;
            case Capture.RangeStart:
                rangeStart = pitch;
                capture = Capture.RangeEnd;
                capturePrompt();
                break;
            case Capture.RangeEnd:
                if (pitch < rangeStart) message("Play the higher endpoint. Esc cancels.");
                else replace(PianoProfile.MidiRange(rangeStart, pitch));
                break;
            default:
                bind(input);
                break;
        }
        return true;
    }

    private void bind(InputKey input)
    {
        string value = input.ToString();
        bool sequential = capture == Capture.Series;
        var key = draft.Keys[captureIndex];
        bool duplicate = sequential
            ? series.Any(k => k.Input == value) || draft.Keys.Any(k => k.Alternate == value)
            : draft.Keys.Where((_, i) => i != captureIndex).Any(k => k.Input == value || k.Alternate == value)
              || (capture == Capture.Alternate ? key.Input : key.Alternate) == value;
        if (input == InputKey.None || duplicate)
        {
            message($"That input is already assigned. Choose another for lane {captureIndex + 1}.");
            return;
        }
        var binding = capture == Capture.Alternate && key.Input.Length > 0 ? key with { Alternate = value } : key with { Input = value };
        if (sequential)
        {
            series.Add(binding);
            if (++captureIndex < draft.Keys.Length) { capturePrompt(); return; }
            replace(series.ToArray());
        }
        else replace(draft.Keys.Select((k, i) => i == captureIndex ? binding : k).ToArray());
    }
}
