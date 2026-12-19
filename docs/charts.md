# Importing and editing charts

[Project home](../README.md) · [Keyboard profiles](playing.md) · [Example charts](../examples/piano-import/README.md)

## Choose a song

In **Settings → Gameplay → osu!piano → Songs**, search for a pack or song and filter by key count. **Not owned** finds missing packs. **Outdated** finds older or incomplete installations. Select the download or update icon to import the whole set, then click the osu! notification to open it.

![A Piano beatmap, its difficulty list and leaderboard in song select](../server/feature-song-select.webp)

## Import your own files

You can drop a song ZIP directly into osu!(lazer). To import an extracted folder, open **Settings → Gameplay → osu!piano → Import song → Import song folder…**, browse to the folder and click **Import** followed by its name.

The importer checks the selected folder and up to two levels below it. Once it finds a song or pack, it stops descending that branch. Keep each song's charts and audio together. With the standalone DLL, you can drop a folder anywhere in the game window while the Piano settings are open. In the custom client, drop it on the import area.

| Format | Files to put in the folder | Try it |
| --- | --- | --- |
| MusicXML | A piano score in `.musicxml`, `.xml` or `.mxl` format | [Hot Cross Buns](../examples/first-song/Hot-Cross-Buns) |
| bmson | A `.bmson` chart and its referenced audio files | [48K Ode to Joy](../examples/piano-import/48K-bmson/Ode-to-Joy) |
| Rock Band 3 Pro Keys | A chart MIDI, a synchronized audio mix and optionally `song.ini` | [Prelude in C](../examples/piano-import/RB3-Pro-Keys/Prelude-in-C) |

Imported charts appear as native Piano maps even when conversions are hidden. Reimporting a set updates the local copy. If the game reports no suitable songs, check the folder depth and the format-specific requirements below.

## MusicXML

Export the score at sounding pitch and write out repeats. Both staves share one keyboard. The importer reads chords, voices, rests, ties and tempo changes. Repeated notes leave a small release gap and short notes become taps. Mark a note with tenuto (`<notations><articulations><tenuto/></articulations></notations>`) to keep its written duration as a hold when at least 180 ms are available after allowing for the next press.

### Set the range, sound and difficulty

Add fields to the score's existing `identification/miscellaneous` element. For example, a 37-key arrangement with a celesta sound can use this block.

```xml
<identification>
  <miscellaneous>
    <miscellaneous-field name="osu-piano-keys">37</miscellaneous-field>
    <miscellaneous-field name="osu-piano-tone">celesta</miscellaneous-field>
    <miscellaneous-field name="osu-piano-difficulty">Right hand</miscellaneous-field>
  </miscellaneous>
</identification>
```

| Field | Accepted values and defaults |
| --- | --- |
| `osu-piano-keys` | 25, 32, 37, 49, 61, 73, 76 or 88. Without this field, the importer checks the folder and its parent for a size such as `37-Keys` or `37-Tasten`, then defaults to 88 keys (A0–C8). |
| `osu-piano-tone` | `marimba`, `celesta`, `tines` or `pluck`. Omit the field for grand piano. |
| `osu-piano-difficulty` | A name to display separately from the work title. By default the importer uses the file name without its extension. |

Song select plays a rendered preview. During play, pressing a key produces its note, including between written notes. All five sounds cover 88 keys. MIDI velocity controls the attack and selects a sample layer on the FluidR3 grand piano. Computer keyboard input, replays and Autoplay use a fixed velocity. Holding a key lets it ring and releasing it damps the sound.

### Group arrangements and packs

Scores with the same title and composer become difficulties in one beatmap set. Reimporting the same difficulty name and key count replaces that arrangement. Add a `background.jpg` or `background.png` to the song folder for custom artwork.

For a pack of different pieces, put the pack title in a single line in `song-pack.txt`. Place each `.musicxml` file in a direct subfolder.

```text
Scales/
├── song-pack.txt
├── background.jpg
├── Major/
│   └── C-major.musicxml
└── Minor/
    └── A-minor.musicxml
```

Import **Scales** to create one set with two difficulties. Reimport the complete folder when updating the pack. The manifest describes the entire set, so omitted pieces are removed from that local set.

## bmson

The importer mixes keysounds and background channels into a WAV backing track of up to 30 minutes per difficulty.

- `keyboard-24k` keeps 24 piano keys. Wheel events use up to two additional lanes.
- `keyboard-24k-double` and `keyboard-24k-dp` keep both 24-key blocks. The second block starts at lane 25. Wheel events use lanes 49–52.

For a 52-lane chart with a smaller profile, the ruleset maps the 48 piano keys first. It assigns wheel directions to **↑**, **↓**, **←** and **→** when available, then looks for unused inputs.

## Rock Band 3 Pro Keys

Use a `.mid` or `.midi` chart with a synchronized OGG, MP3, WAV or FLAC mix. If the folder contains several audio files, give the desired track the same base name as the MIDI file, such as `notes.mid` and `notes.ogg`. The optional `[song]` section of `song.ini` supplies the title, artist and charter.

Each populated track becomes a difficulty. The supported track names are `PART REAL_KEYS_E` (Easy), `PART REAL_KEYS_M` (Medium), `PART REAL_KEYS_H` (Hard) and `PART REAL_KEYS_X` (Expert). The 25 pitches span MIDI 48–72 (C3–C5). Notes up to one third of a beat become taps. Longer notes become holds. Range changes and phrase markers don't add playable notes.

## Convert existing beatmaps

Enable converted beatmaps in song select to play osu!standard maps. The [custom desktop client](../CONTRIBUTING.md#run-the-custom-desktop-client) also lists osu!mania maps for conversion.

The converter uses the original lane or horizontal position to choose a hand and pitch. It preserves tap timing and hold duration. A hand can move to another octave after a rest of at least 350 ms, measured from the release for holds. Each hand can play up to five notes at once. If neither hand has a free key, the converter skips the extra note.

In the custom client, **Group → Piano map origin** separates native maps from osu!mania and osu!standard conversions. Search with `origin=native`, `origin=mania` or `origin=osu`. Try `source=bmson` or `source=Rock` to find imports.

## Create or edit a difficulty

1. Select **osu!piano** and open the beatmap editor. In **Song Setup** (F4), set **Key count** from 1 to 88.
2. In **Compose**, use **2** for taps and **3** for holds.
3. In **Song Setup → Hit sounds**, choose **Regular hitsounds** for map or skin samples. **Piano**, **Marimba**, **Celesta**, **Tines** and **Pluck** play the pitch of each lane. The backing track continues for ordinary maps. For MusicXML scores, the instrument replaces the rendered piano track.
4. Save with **File → Save** or **Ctrl+S**. In the standalone ruleset, confirm any change to the key count so the editor can save and reopen the difficulty at its new size. You can also save a new draft when leaving the editor.

In the custom client, open a Piano or osu!mania difficulty and choose **File → Create new difficulty → osu!piano** to copy its lanes, chords, holds and timing. When you reduce the key count, the editor redistributes the notes. If a chord needs more keys than the new layout provides, the editor keeps the previous size.
