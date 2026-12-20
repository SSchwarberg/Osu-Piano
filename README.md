<h1 align="center">osu!piano</h1>

<p align="center">
  Play falling notes on a computer keyboard or MIDI piano in osu!(lazer).
</p>

<p align="center">
  <a href="docs/playing.md"><img alt="1 to 88 keys" src="https://img.shields.io/badge/keys-1%E2%80%9388-38bdf8"></a>
  <a href="CONTRIBUTING.md"><img alt=".NET SDK 10" src="https://img.shields.io/badge/.NET-10-a78bfa"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-34d399"></a>
  <a href="https://osu-piano.org/discord"><img alt="Join the osu!piano Discord" src="https://img.shields.io/badge/Discord-Join%20us-5865F2?logo=discord&amp;logoColor=white"></a>
</p>

[![A 25-key piano with blue and orange notes falling toward the matching keys](server/playfield.webp)](https://osu-piano.org/#overview)

<p align="center">
  <a href="https://github.com/SSchwarberg/Osu-Piano/releases"><strong>Releases</strong></a> ·
  <a href="server/osu-piano-intro.mp4">Gameplay preview (MP4)</a> ·
  <a href="https://osu-piano.org/maps">Browse maps</a> ·
  <a href="https://osu-piano.org/rankings">Rankings</a> ·
  <a href="https://osu-piano.org/privacy">Privacy</a>
</p>

osu!piano is a community-made ruleset for desktop osu!(lazer). Start with a three-note melody, play a familiar osu! beatmap, or import sheet music and practice both hands together. **Stop Motion** waits at each note or chord until you play it.

## Install the ruleset

Scores stay local until you join the public rankings. You can choose separately whether to share replays or let others watch you play. [Privacy policy](https://osu-piano.org/privacy)

1. Download `osu.Game.Rulesets.Piano.dll` from [GitHub Releases](https://github.com/SSchwarberg/Osu-Piano/releases). If no DLL is available, [build it from source](CONTRIBUTING.md#build-the-standalone-dll).
2. In osu!(lazer), choose **Settings → Open osu! folder**, then close the game.
3. Copy the DLL into the `rulesets` subfolder. Create the folder if needed.
4. Restart osu!(lazer) and select the piano keyboard icon in the mode picker.

## Play your first song

**Computer keyboard** is active on a fresh install. For MIDI, enable **Settings → Input → MIDI**, then open **Settings → Gameplay → osu!piano → Keyboard profiles**. Choose a preset for **25, 37, 49, 61 or 88 keys**, or [map a custom range](docs/playing.md#custom-keys).

Follow the [first song guide](FIRST-SONG.md) to import **Hot Cross Buns** and select **Beginner 1**. The first three notes are **E4 → D4 → C4**. On a QWERTY keyboard, press <kbd>E</kbd> → <kbd>W</kbd> → <kbd>Q</kbd> as the notes reach the keys. Hold a long note until its tail reaches the keyboard.

## Choose a layout

| MIDI | Circles | Rectangles |
| :---: | :---: | :---: |
| ![Notes aligned with black and white piano keys](server/layout-midi.webp) | ![Round notes falling into colored rings](server/layout-circles.webp) | ![Flat notes above evenly spaced lanes](server/layout-rectangles.webp) |

These screenshots show the same 24-key chart. In a **Custom keys** profile, open **Gameplay layout** to switch between these styles or choose **Own Skin** to use your active osu!mania skin.

## What you can play

- **Browse songs.** Open **Settings → Gameplay → osu!piano → Songs** to search by title, filter by key count and download a pack.
- **Play your library.** Show converted beatmaps in song select to play osu!standard maps with your active profile.
- **Import a score.** Bring in MusicXML, 24K or 48K bmson, or Rock Band 3 Pro Keys. The [example charts](examples/piano-import/README.md) include short arrangements of music by Bach and Beethoven.
- **Make a map.** Write taps and holds in the editor and choose an instrument for each difficulty.
- **Play online.** Choose **Online & updates → Enable online features** to publish eligible scores and compare your results with other players.

## Guides

| Guide | What you'll find |
| --- | --- |
| [Playing and MIDI setup](docs/playing.md) | Key ranges, bindings, layouts, practice and updates |
| [Importing and editing charts](docs/charts.md) | File formats, MusicXML fields, song packs and editor controls |
| [Online play](docs/online.md) | Score uploads, replays, rankings, performance points and spectating |
| [Running a local server](docs/server.md) | Local testing, publishing maps and moderation |

## Build from source

With Git, Python 3.11+ and the .NET 10 SDK installed, run these commands from the repository root to start the custom desktop client.

```sh
python3 setup-lazer.py
dotnet run --project lazer/osu.Desktop/osu.Desktop.csproj -c Debug
```

The setup script fetches a pinned osu! revision and applies the Piano integration patch. The custom client also lets you select osu!mania maps for conversion and group maps by origin.

## Contributing

[Report a bug or suggest a feature](https://github.com/SSchwarberg/Osu-Piano/issues). For a gameplay issue, include your osu! version, input device, key count and steps to reproduce it. See [CONTRIBUTING.md](CONTRIBUTING.md) for standalone builds, tests and changes to the osu! integration.

## Credits and license

osu!piano is an unofficial project built on [osu!](https://github.com/ppy/osu) and osu!mania. The project code uses the [MIT license](LICENSE). See [ppy’s license](patches/LICENCE) and the [FluidR3 sample credits](lazer/osu.Game.Rulesets.Piano/Resources/Samples/Piano/FluidR3-LICENSE.txt).

The rankings use flag glyphs from [Noto Color Emoji](https://github.com/googlefonts/noto-emoji), distributed under the [SIL Open Font License](server/NOTO-LICENSE.txt).

The [starter score](examples/first-song/Hot-Cross-Buns/Hot-Cross-Buns.musicxml) and [import examples](examples/piano-import/README.md) credit their sources. The gameplay video includes its music credits in the MP4 metadata.
