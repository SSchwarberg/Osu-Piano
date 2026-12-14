# Contributing to osu!piano

[Project home](README.md) · [Report an issue](https://github.com/SSchwarberg/Osu-Piano/issues) · [Local server guide](docs/server.md)

For a bug report, include the osu!(lazer) and Piano versions, whether you used the standalone DLL or the custom client, and steps to reproduce the problem. For input issues, include your device, key count and layout. For an import issue, a small chart that you can share helps isolate the problem.

## Set up the source tree

Install **Git**, **Python 3.11 or newer** and the **.NET 10 SDK**. Run the commands below from the repository root. Replace `python3` with your Python launcher if needed.

```sh
python3 setup-lazer.py
```

[The setup script](setup-lazer.py) fetches [osu! revision 8a665636a3](https://github.com/ppy/osu/commit/8a665636a339c5a2f63ddc84bba9cf972ca4cca7) into a temporary Git repository, applies [the integration patch](patches/lazer.patch) and copies missing files into `lazer/`. The first .NET build restores NuGet packages.

If you already have a local clone of `ppy/osu` containing that commit, use it for the source step instead.

```sh
python3 setup-lazer.py --source /path/to/osu
```

You can rerun setup to restore missing files. If a local file differs, setup stops and prints its path. Save that file outside `lazer/` before moving it aside, rerun setup and compare your edits with the restored version.

## Build the standalone DLL

To play in a regular desktop installation of osu!(lazer), run setup first, then build the standalone project.

```sh
dotnet build lazer/osu.Game.Rulesets.Piano.Standalone -c Release
```

The build exports these files under `artifacts/rulesets/Release/`.

- `osu.Game.Rulesets.Piano.dll` goes in the game's `rulesets` folder.
- `FIRST-SONG.md` and `Hot-Cross-Buns/` are the [starter lesson](FIRST-SONG.md) and its score.

For a specific Linux AppImage, point the build at the directory containing the extracted client assemblies. Replace the sample path with yours.

```sh
dotnet build lazer/osu.Game.Rulesets.Piano.Standalone -c Release -p:LazerReferenceDirectory=/path/to/squashfs-root/usr/bin
```

To copy the DLL into a local installation on build, close osu!(lazer) and add `-p:PianoInstallDirectory=/path/to/rulesets`. By default the export stays in `artifacts/`. The standalone ruleset has been tested with desktop version `2026.1117.0-lazer`.

## Run the custom desktop client

After setup, start the client with the integrated Piano ruleset.

```sh
dotnet run --project lazer/osu.Desktop/osu.Desktop.csproj -c Debug
```

Use this client to test osu!mania conversions, grouping by map origin and editor integration. A desktop build also exports the standalone DLL under `artifacts/rulesets/Debug/` or `artifacts/rulesets/Release/`, depending on the configuration.

## Where to make changes

| Path | Contents |
| --- | --- |
| [Piano ruleset](lazer/osu.Game.Rulesets.Piano) | Gameplay, profiles, importers, online features, skins and resources |
| [Standalone project](lazer/osu.Game.Rulesets.Piano.Standalone) | Integration with the regular client, built with `PIANO_STANDALONE` |
| [Piano tests](lazer/osu.Game.Rulesets.Mania.Tests) | Import, layout, conversion, editor, replay and practice tests |
| [Integration patch](patches/lazer.patch) | Changes to the upstream client and osu!mania |
| [Server](server) | Python score service, website and admin dashboard |

Git ignores downloaded osu! files. If you edit one of them, include the change in `patches/lazer.patch` or it will be missing from the next checkout.

### Update the integration patch

For changes to upstream files, use a separate, clean osu! checkout at the pinned revision. These commands assume that `../osu-integration` is that checkout. Start with a clean working tree there.

```sh
git -C ../osu-integration rev-parse HEAD
git -C ../osu-integration status --short
git -C ../osu-integration apply --index "$PWD/patches/lazer.patch"
```

Edit the affected upstream files in that checkout, then stage the intended files there. The index already contains the existing Piano patch. Review the complete staged diff before exporting it.

```sh
git -C ../osu-integration diff --cached --stat
git -C ../osu-integration diff --cached --full-index --binary > patches/lazer.patch.new &&
  mv patches/lazer.patch.new patches/lazer.patch
```

Test the updated patch with `python3 setup-lazer.py` in a fresh Piano checkout containing your new patch. Keep the two Piano projects and their tests in this repository as ordinary source files.

## Run tests

The Python tests run independently of the osu! source tree.

```sh
python3 -m unittest discover -s server
```

After setup, run the Piano tests in the osu!mania test project.

```sh
dotnet test lazer/osu.Game.Rulesets.Mania.Tests --filter "FullyQualifiedName~Piano|FullyQualifiedName~MidiKeyboardLayout|FullyQualifiedName~BmsonImport|FullyQualifiedName~MusicXmlImport|FullyQualifiedName~ProKeysImport"
```

For changes to imports or controls, try [the first song](FIRST-SONG.md) and compare the [example charts](examples/piano-import/README.md) with their expected note counts. For online changes, use [a local server](docs/server.md).

## Submit a change

Create a branch from `main`, keep the change focused and review `git diff --cached` before committing. Leave local songs, profiles, credentials and build outputs out of the commit. In the pull request, explain what changed, how to try it and which tests you ran. Include a screenshot for visible gameplay changes when it helps show the difference.

## Publish a release

Both builds read the default version from [server/client-version.txt](server/client-version.txt). To override it for one build, add a property such as `-p:Version=1.2.3` or `-p:Version=1.2.3-beta.2`.

Use a matching tag such as `v1.2.3-beta.2` and mark beta versions as prereleases. Attach `osu.Game.Rulesets.Piano.dll` as a separate release asset so the in-game updater can install it. A ZIP can also include the starter lesson for manual installation.

The server exposes stable release metadata at `GET /v1/releases/latest`, the newest eligible beta or stable build at `GET /v1/releases/latest?channel=beta`, and the catalog at `GET /v1/releases`.
