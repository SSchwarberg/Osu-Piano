# Piano import examples

In lazer with the Piano ruleset installed, open **Settings → Gameplay → osu!piano**. Choose **Import song folder…**, open this `piano-import` folder, a format folder, or an individual song folder, then click **Import ‹folder name›**. With the installed ruleset you can also drop the folder into the game window while the piano settings are open. Each bmson and Pro Keys folder includes its chart and a piano recording rendered for that arrangement with FluidSynth and FluidR3 GM. There is one beat of lead-in.

| Song folder | Expected result |
|---|---|
| [48K-bmson/Ode-to-Joy](48K-bmson/Ode-to-Joy) | One 48-lane chart with 116 notes. Both keyboard blocks carry voices from the score. |
| [48K-bmson/Prelude-in-C](48K-bmson/Prelude-in-C) | One 52-lane chart with 64 piano notes and four added wheel accents, one per bar. |
| [RB3-Pro-Keys/Ode-to-Joy](RB3-Pro-Keys/Ode-to-Joy) | Two 25-key charts. Easy follows the melody (30 notes). Expert adds the alto (60 notes total). |
| [RB3-Pro-Keys/Prelude-in-C](RB3-Pro-Keys/Prelude-in-C) | Two 25-key charts. Easy follows the sustained lower voices (16 notes). Expert adds the arpeggios (64 notes total). |

## Additional bmson song folders

These pairs use later measures from the same two public-domain scores linked below. Drop each individual song folder into the importer.

| Source excerpt | 24K | 48K |
|---|---|---|
| Beethoven, bars 9–12 | [Middle phrase](24K-bmson/Ode-to-Joy-Middle-Phrase) · 31 notes, upper voices lowered by a whole tone | [Middle phrase](48K-bmson/Ode-to-Joy-Middle-Phrase) · 63 notes, four voices at score pitch |
| Bach, bars 5–8 | [Arpeggios](24K-bmson/Prelude-in-C-Bars-5-8) · 64 piano notes lowered by 11 semitones and four accents alternating between two wheel lanes | [Arpeggios](48K-bmson/Prelude-in-C-Bars-5-8) · 64 piano notes at score pitch and four accents, one per wheel lane |

## Scores and arrangements

**Ludwig van Beethoven, Ode to Joy.** The first eight bars follow Peter Chubb’s public-domain SATB edition for Mutopia at 100 BPM. The bmson arrangement merges unisons onto single keys. The Pro Keys arrangement takes the upper voices down a whole tone to fit the keyboard. [Mutopia edition 528](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=528) · [Source score](https://github.com/MutopiaProject/MutopiaProject/blob/master/ftp/BeethovenLv/ode/ode.ly)

**Johann Sebastian Bach, Prelude in C major, BWV 846.** The first four bars follow the public-domain Mutopia edition at 60 BPM. The score credits Shay Rojansky, Han-Wen Nienhuys, Tobias Erbsland and Javier Ruiz-Alma. The bmson version retains the original pitches and adds wheel cues for testing. The Pro Keys arrangement moves the excerpt down a perfect fifth. [Mutopia edition 5](https://www.mutopiaproject.org/cgibin/piece-info.cgi?id=5) · [Source score](https://github.com/MutopiaProject/MutopiaProject/blob/master/ftp/BachJS/BWV846/wtk1-prelude1/wtk1-prelude1.ly)
