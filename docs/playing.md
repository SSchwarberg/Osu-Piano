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

Choose **+ New profile → Custom keys** for any layout from 1 to 88 lanes. Select **Assign in order** and play each input from left to right. For a continuous MIDI range, choose **Assign MIDI Key-Range** and play the lowest and highest notes. Press **Esc** to cancel capture.

Each lane has a **Primary** binding and an optional **Alternate** binding. Either one plays the same note. Select the key name on the left to change its pitch, remove an alternate binding or delete a lane. Each input and pitch can appear only once in a profile. Only assigned lanes appear in the preview and saved profile.

### Save and switch profiles

Drag the three bars beside a profile to reorder the list. The highlighted row moves with you. Reordering keeps the active profile selected.

**Save only** keeps the current profile active. **Save & use** activates the new one immediately. To switch later, open a saved profile and select **Activate Profile**. The **•••** menu lets you rename or delete profiles. Deleting the last one restores both starter profiles and activates **Computer keyboard**.

The ruleset stores saved profiles in `Osu-Piano/profiles.json` under your local application data directory. Edits take effect when you save.

### Sustain pedal

Open the profile you play with, select **Free play** or **Pedal Guide** under **Sustain pedal**, then save. **Off** is the default. Both modes work with existing charts and leave score, accuracy, combo and PP unchanged.

Hold **Space** to try sustain without hardware. Under **Pedal key (optional)**, select the current key or **Assign key** to bind an unused computer key. Select **×** to clear the shortcut and keep MIDI sustain enabled. A MIDI sustain pedal works in both modes with **Settings → Input → MIDI** enabled. The switch is down at CC64 values 64–127 and up at 0–63.

- **Free play** lets you decide when to sustain. Play a note, hold the pedal and release the key. Gold marks the notes that keep ringing. Release the pedal to damp them. A physically held key keeps sounding.
- **Pedal Guide** moves the cues with the notes. Press when the gold **↓ Pedal** line reaches the keys and release when the cyan **↑ Lift** line gets there. A gold line connects the two cues. On crowded passages you may see only the timing lines. A gold stripe along the keys shows when you are actually pressing the pedal.

The guide looks for broken major and minor chords where sustain can connect an earlier note to a later one. It skips scales, repeated notes and chords that are already held together. Suggestions come from the chart, so some songs have no cues. The guide never presses the pedal for you.

Release hold notes on time even while sustaining. The pedal controls live instrument samples. On charts without a live instrument, enabling the pedal adds a piano layer alongside the original audio. Automatic accompaniment and recorded backing tracks keep their own timing.

### Pedal Challenge

Select **Mods → Difficulty Increase → Pedal Challenge (PC)** to score pedal timing. This turns on the guide for the play and keeps your saved profile unchanged. Use your MIDI sustain pedal or the optional pedal key (**Space** by default).

Press within 180 ms of the gold line, hold continuously and lift within 180 ms of the cyan line. Up to 10% of the score depends on the pedal. Each passage gives equal credit for the press and the matching lift. Holding through the whole song earns no pedal credit. A chart with no eligible cues keeps its normal score. Note accuracy, combo and PP calculations stay unchanged.

Replays use the recorded score adjustment. Individual pedal gestures remain local.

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

On songs with automatic accompaniment, play the bright notes. The dim notes play by themselves and never affect your score or combo. Open the left Piano Prisma sidebar and click **Show auto-play keys** to hide or restore the dim notes. The accompaniment keeps playing either way. The setting is remembered between songs.

## Practice a difficult passage

Open **Mods → Training** (shown as **Fun** on some clients). Choose **Auto-Play Left** to practice your right hand or **Auto-Play Right** to practice your left. The darker side plays automatically. The split falls at the octave change nearest the middle. A keyboard spanning one octave or less splits in the middle. A single key stays manual.

**Stop Motion** waits for you at each note or chord. With one side on Auto-Play, it waits only for your part.

### Learn hand positions

Use these two optional training mods separately or together. They follow your chart's keyboard profile and ignore automatic accompaniment and Auto-Play lanes.

| Mod | How to use it |
| --- | --- |
| **Hand Position Preview (HPP)** | Match falling notes to the coloured fingers. When your hand needs to move, a bright double arrow beside the incoming note shows the direction. The markers slide to their new keys. You can hide the numbers and set the warning time from one to five seconds. The default is three seconds. |
| **Rewind (RW)** | After a miss, listen for the rewind sound and use the two-second countdown to get ready. You can adjust the rewind length and retry limit. The defaults are four seconds and two retries per passage. |

Read both hands from left to right. Each row uses the same five colours in order — cyan, gold, violet, mint and pink. L1 is the left little finger and L5 is the left thumb. R1 is the right thumb and R5 is the right little finger. These are game positions. Standard piano fingering counts from the thumb on both hands.

Match each falling note to the colour of the finger you will use when it reaches the keys. Two notes on the same key can have different colours across a hand change. The markers sit near the strike line and brighten over the last 1.2 seconds before each note. Chords light up together. When one hold leads straight into the next, the markers start moving just before the change so they arrive on time, even with Stop Motion. Custom skin artwork can affect the final tint.

The guide keeps five positions visible for each hand with a manual part, including during rests, as long as that side has five keys. MIDI suggestions follow the upcoming notes and the same split as side Auto-Play. The guide favours C or F positions when they fit. Black keys use only the three inner fingers (L2–L4 and R2–R4). The guide moves your hand when a previous position would put an outside finger on a black key. MIDI reports the key you played and cannot verify which finger you used. On a computer keyboard, follow your assigned keys.

In the left-hand E3 position, the five resting keys are E3, F3, G3, A3 and B3. When the passage uses all three nearby black keys at the 25-key split, L2 reaches F♯3, L3 reaches G♯3 and L4 reaches A♯3. L1 and L5 stay on E3 and B3. If a chord or a limited custom layout leaves no valid inner finger, the guide omits the unavailable suggestion.

The cyan **L** arrow guides your left hand and the orange **R** arrow guides your right. The number beside the arrow counts how many white keys to move L1 or R1. For example, moving R1 from C4 to E4 takes two steps to the right. On other layouts, count columns.

Rewind looks for a break with at least one second before the next note. In a continuous run with less time to prepare, the song waits for you to play the first note or chord. A long hold can move the checkpoint earlier. If you miss an earlier note on the next attempt, you return to the same checkpoint.

Rewind restores your score, combo, accuracy and health to the rewind point. Only the replacement attempt counts for that section. When you reach the retry limit, the song continues.

Each active mod has its own icon at the bottom of the right sidebar. **Hand Position Preview keeps normal score and PP eligibility.** **Rewind, Stop Motion and each side Auto-Play mod** multiply your score by 0.25 each. These plays earn **0 PP** and can appear on the [global leaderboard](online.md). Both hands count in side Auto-Play. A song's built-in automatic accompaniment is separate and never affects score or accuracy.

Use **Selected Mods** to compare scores with the same aids.

### Other practice tips

- **No Fail** keeps the song moving even if you miss notes. It reduces [performance points](online.md#performance-points).
- For a long note, hold the key until the end of the bar reaches the keyboard.

## Update the standalone DLL

1. Open **Settings → Gameplay → osu!piano → Online & updates** and select **Check for updates**. This checks the latest stable version. The game never downloads or replaces the DLL.
2. Select **View release** to open the corresponding GitHub release in your browser. Download `osu.Game.Rulesets.Piano.dll` from **Assets**.
3. Choose **Settings → Open osu! folder**, then close osu!(lazer). Save a copy of the previous DLL outside the `rulesets` folder if you want to keep a backup.
4. Replace the DLL in `rulesets` and restart osu!(lazer).
