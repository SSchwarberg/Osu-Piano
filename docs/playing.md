# Playing osu!piano

[Project home](../README.md) · [First song](../FIRST-SONG.md) · [Import and edit charts](charts.md)

![A 25-key chart with song information on the left and score, accuracy and combo on the right](../server/piano-preview.webp)

## Set up your keyboard

Open **Settings → Gameplay → osu!piano → Keyboard profiles**. Each profile saves the keys you play and the layout you see. In the custom desktop client you can also open **Settings → Key bindings → osu!piano**.

The **Computer keyboard** starter profile spans C3–C5. On QWERTY, the lower octave starts on **Z** and the upper octave starts on **Q**. The second starter profile, **25-key MIDI**, covers the same pitches.

### MIDI presets

1. Connect your keyboard, turn it on and enable **MIDI** in **Settings → Input**.
2. Open **Keyboard profiles → + New profile**, give it a name and select **MIDI keyboard**.
3. Choose a size. If your keyboard starts on a different pitch, set **Lowest note** or select **Detect from keyboard** and play the lowest key.
4. Check the range in the preview and select **Save & use**.

| Preset | Default range |
| ---: | --- |
| 25 keys | C3–C5 |
| 37 keys | C3–C6 |
| 49 keys | C2–C6 |
| 61 keys | C2–C7 |
| 88 keys | A0–C8 |

Middle C is **C4** (MIDI 60). The supported pitch range is A0–C8 (MIDI 21–108). If your instrument labels middle C differently, use detection to check the actual notes it sends.

### Custom keys

Choose **+ New profile → Custom keys** for any layout from 1 to 88 lanes. Select **Assign in order** and play each input from left to right. For a continuous MIDI range, choose **Learn MIDI range…** and play the lowest and highest notes. Press **Esc** to cancel capture.

Each lane has a **Primary** binding and an optional **Alternate** binding. Either one plays the same note. Select the key name on the left to change its pitch, remove an alternate binding or delete a lane. Each input and pitch can appear only once in a profile. Only assigned lanes appear in the preview and saved profile.

### Save and switch profiles

**Save only** keeps the current profile active. **Save & use** activates the new one immediately. To switch later, open a saved profile and select **Use profile**. The **•••** menu lets you rename or delete profiles. Deleting the last one restores both starter profiles and activates **Computer keyboard**.

The ruleset stores saved profiles in `Osu-Piano/profiles.json` under your local application data directory. Edits take effect when you save.

## How a chart picks a profile

For a native Piano chart, the active profile wins if its key count matches. Otherwise, the first exact match in the list wins. Drag profiles by the handle on the left to change their priority.

Without an exact match, the ruleset builds a keyboard for the chart and reuses matching bindings where possible. A typical 32-lane chart gets C3–G5. Charts with 86–88 lanes start at A0 to stay within the piano range. Some [import formats](charts.md) have their own pitch and wheel mappings.

For converted osu!standard and osu!mania beatmaps, the active profile determines the number of lanes.

## Read the playfield

MIDI presets always show piano keys. To change the appearance, select **Custom keys → Gameplay layout** in the profile editor.

| Gameplay layout | What to look for |
| --- | --- |
| **MIDI** | Black keys sit between white keys. A line marks each new octave at C. The first octave is blue, then colors alternate between blue and orange. Black keys use indigo and copper. |
| **Circles** | Tap when a note reaches its matching ring. A rounded bar shows how long to hold a note. |
| **Rectangles** | The black and white targets show their primary bindings. A held key lights up its lane. |
| **Own Skin** | The first two columns of your active skin’s 7K osu!mania layout repeat across the keyboard. A divider marks the center. The skin also supplies lighting, hit effects, judgments and hitsounds. |

MIDI presets label keys with pitches such as C4 or F♯4. Falling notes show the note name without the octave. A custom profile with the MIDI layout shows the assigned input names instead.

Move the mouse during a song to reveal the arrows on either side. Each arrow toggles one sidebar. The playfield expands into the available space and remembers your choice. The arrows fade after 1.2 seconds of inactivity. The Piano Prisma sidebars show song progress, health, score, accuracy, combo, hit statistics and active mods.

## Practice a difficult passage

- **Stop Motion** waits at each note or chord until you play it. Look under **Fun** in the standalone ruleset or **Training** in the custom client. Stop Motion plays stay local.
- **No Fail** keeps the song moving even if you miss notes. It reduces [performance points](online.md#performance-points).
- For a long note, hold the key until the end of the bar reaches the keyboard.

## Update the standalone DLL

Open **Settings → Gameplay → osu!piano → Online & updates → Check for updates**. Stable is the default channel. Enable **Include Piano beta releases** to see prereleases as well.

Choose **Download update** to install an available version, then restart osu!(lazer). The updater verifies the GitHub release asset’s SHA-256 digest, size, assembly name and version before replacing the installed DLL. ZIP-only releases require a manual download.

To restore the previous version, close the game and replace `rulesets/osu.Game.Rulesets.Piano.dll` with `rulesets/osu.Game.Rulesets.Piano.dll.previous`, removing the `.previous` suffix.
