using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Formats;
using osu.Game.IO;
using osu.Game.Rulesets.Piano;

namespace osu.Game.Rulesets.Mania.Tests;

[TestFixture]
public class MusicXmlImportTest
{
    [Test]
    public void TenutoPreservesWrittenDurationAndRoomForRepeatedKeys()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "score.musicxml"), """
                <score-partwise><part-list><score-part id="P1"><part-name>Piano</part-name></score-part></part-list>
                <part id="P1"><measure><attributes><divisions>4</divisions></attributes><sound tempo="120"/>
                <note><pitch><step>C</step><octave>4</octave></pitch><duration>4</duration>
                <notations><articulations><tenuto/></articulations></notations></note>
                <note><pitch><step>C</step><octave>4</octave></pitch><duration>4</duration></note>
                <note><pitch><step>D</step><octave>4</octave></pitch><duration>4</duration>
                <notations><articulations><tenuto/></articulations></notations></note>
                </measure></part></score-partwise>
                """);
            using var song = PianoSong.Prepare(root.FullName);
            var events = File.ReadAllLines(Directory.GetFiles(song.Directory, "*.osu").Single()).TakeLast(3).ToArray();
            Assert.That(events[0], Does.Contain(",0,128,0,435:"));
            Assert.That(events[1], Does.EndWith(",500,1,0"));
            Assert.That(events[2], Does.Contain(",1000,128,0,1500:"));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void AccompanimentSurvivesConversionWithoutAddingJudgements()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "score.musicxml"), """
                <score-partwise><identification><miscellaneous>
                <miscellaneous-field name="osu-piano-keys">25</miscellaneous-field>
                <miscellaneous-field name="osu-piano-accompaniment">P2</miscellaneous-field>
                </miscellaneous></identification><part-list>
                <score-part id="P1"><part-name>Piano</part-name></score-part>
                <score-part id="P2"><part-name>Piano</part-name></score-part></part-list>
                <part id="P1"><measure><sound tempo="60"/>
                <note><pitch><step>C</step><octave>4</octave></pitch><duration>2</duration></note>
                </measure></part>
                <part id="P2"><measure><note><rest/><duration>1</duration></note>
                <note><pitch><step>G</step><octave>3</octave></pitch><duration>1</duration></note>
                </measure></part></score-partwise>
                """);
            using var song = PianoSong.Prepare(root.FullName);
            var ruleset = new PianoRuleset();
            using var reader = new LineBufferedReader(File.OpenRead(Directory.GetFiles(song.Directory, "*.osu").Single()));
            var decoded = Decoder.GetDecoder<Beatmap>(reader).Decode(reader);
            var chart = (PianoBeatmap)new PianoConverter(decoded, ruleset, PianoLibrary.Default).Convert();
            Assert.That(chart.HitObjects, Has.Count.EqualTo(1));
            Assert.That(chart.SamplePitches[chart.HitObjects.Single().Column], Is.EqualTo(60));
            Assert.That(chart.Backing, Is.EqualTo(new[] { new PianoBackingNote(55, 1000, 2000) }));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void OnlyFirstBeginnerPacksReplaceTheirPreviousTitles()
    {
        Assert.That(MusicXmlEdition.PreviousPackTitle("25K Beginner Classics #1"), Is.EqualTo("25K Beginner Classics"));
        Assert.That(MusicXmlEdition.PreviousPackTitle("25K Beginner Classics #2"), Is.Null);
        Assert.That(MusicXmlEdition.PreviousPackTitle("25K Beginner Game Songs #1"), Is.EqualTo("25K Beginner Gaming Legends"));
        Assert.That(MusicXmlEdition.PreviousPackTitle("25K Beginner Game Songs #2"), Is.Null);
    }

    [TestCase(25, 48)]
    [TestCase(32, 41)]
    [TestCase(37, 48)]
    [TestCase(49, 36)]
    [TestCase(61, 36)]
    [TestCase(73, 28)]
    [TestCase(76, 28)]
    [TestCase(88, 21)]
    public void ImportsMiddleCInItsInstrumentLane(int size, int firstPitch)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var folder = root.CreateSubdirectory($"{size}-Tasten/song");
            const string score = """
                <score-partwise><identification><miscellaneous>{0}</miscellaneous></identification>
                <part-list><score-part id="P"><part-name>Piano</part-name></score-part></part-list>
                <part id="P"><measure><note><pitch><step>C</step><octave>4</octave></pitch>
                <duration>1</duration></note></measure></part></score-partwise>
                """;
            check(folder, "", size, firstPitch);
            check(root, $"<miscellaneous-field name=\"osu-piano-keys\">{size}</miscellaneous-field>", size, firstPitch);
            check(root, "", 88, 21);

            void check(DirectoryInfo location, string metadata, int expectedSize, int first)
            {
                File.WriteAllText(Path.Combine(location.FullName, "score.musicxml"), string.Format(score, metadata));
                using var song = PianoSong.Prepare(location.FullName);
                var lines = File.ReadAllLines(Directory.GetFiles(song.Directory, "*.osu").Single());
                Assert.That(lines, Does.Contain($"CircleSize:{expectedSize}"));
                Assert.That(lines, Does.Contain("[Events]"));
                Assert.That(lines, Does.Contain("0,0,\"piano-background.jpg\",0,0"));
                Assert.That(File.Exists(Path.Combine(song.Directory, "piano-background.jpg")), Is.True);
                int x = int.Parse(lines.Last().Split(',')[0]);
                Assert.That(x * expectedSize / 512 + first, Is.EqualTo(60));
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void PackGroupsDistinctSongsWithTheirOwnAudioAndKeyboardTone()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "song-pack.txt"), "Song pack 1");
            foreach (string tone in new[] { "celesta", "marimba" })
            {
                var folder = root.CreateSubdirectory(tone);
                File.WriteAllText(Path.Combine(folder.FullName, "score.musicxml"), $"""
                    <score-partwise><work><work-title>{tone} tune</work-title></work>
                    <identification><miscellaneous>
                    <miscellaneous-field name="osu-piano-tone">{tone}</miscellaneous-field>
                    <miscellaneous-field name="osu-piano-difficulty">Easy</miscellaneous-field>
                    </miscellaneous></identification>
                    <part-list><score-part id="P"><part-name>Piano</part-name></score-part></part-list>
                    <part id="P"><measure><note><pitch><step>C</step><octave>4</octave></pitch><duration>1</duration></note></measure></part></score-partwise>
                    """);
            }

            Assert.That(PianoSong.FindSongFolders(root.FullName), Is.EqualTo(new[] { root.FullName }));
            using var song = PianoSong.PrepareFiles(root.FullName, PianoSong.ImportGroups(root.FullName).Single());
            Assert.That(song.Count, Is.EqualTo(2));
            Assert.That(song.Edition!.IsPack, Is.True);
            var audioFiles = Directory.GetFiles(song.Directory, "*.wav");
            Assert.That(audioFiles.Select(PianoSong.FileHash).Distinct().Count(), Is.EqualTo(2));
            foreach (string chart in Directory.GetFiles(song.Directory, "*.osu"))
            {
                var lines = File.ReadAllLines(chart);
                var audio = lines.Single(l => l.StartsWith("AudioFilename:"))["AudioFilename:".Length..];
                var tone = KeyboardTone.FromAudio(audio);
                Assert.That(lines, Does.Contain("Title:Song pack 1"));
                Assert.That(lines, Does.Contain($"Version:Easy · {tone} tune"));
                Assert.That(File.Exists(Path.Combine(song.Directory, audio)), Is.True);
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Test]
    public void RepeatedPitchHasTimeToReleaseBeforeItsNextAttack()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "repeat.musicxml"), """
                <score-partwise><part-list><score-part id="P"><part-name>Piano</part-name></score-part></part-list>
                <part id="P"><measure><direction><sound tempo="120"/></direction>
                <note><pitch><step>G</step><octave>3</octave></pitch><duration>2</duration></note>
                <note><pitch><step>G</step><octave>3</octave></pitch><duration>1</duration></note>
                </measure></part></score-partwise>
                """);
            using var song = PianoSong.Prepare(folder.FullName);
            var hits = File.ReadLines(Directory.GetFiles(song.Directory, "*.osu").Single())
                           .SkipWhile(s => s != "[HitObjects]").Skip(1).ToArray();
            Assert.That(hits, Has.Length.EqualTo(2));
            Assert.That(hits[0], Does.Contain(",192,0,128,0,935:"));
            Assert.That(hits[1], Does.Contain(",192,1000,1,0"));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Test]
    public void ImportsTimewiseChordAndTiedPitchAcrossTempoChange()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "settings.xml"), "<config/>");
            Assert.That(PianoSong.FindSongFolders(folder.FullName), Is.Empty);
            File.WriteAllText(Path.Combine(folder.FullName, "score.xml"), """
                <score-timewise><part-list><score-part id="P"><part-name>Piano</part-name></score-part></part-list>
                <measure number="1"><part id="P"><attributes><divisions>2</divisions></attributes>
                <direction><sound tempo="120"/></direction>
                <note><pitch><step>C</step><octave>4</octave></pitch><duration>2</duration><tie type="start"/></note>
                <note><chord/><pitch><step>E</step><octave>4</octave></pitch><duration>2</duration></note></part></measure>
                <measure number="2"><part id="P"><direction><sound tempo="60"/></direction>
                <note><pitch><step>C</step><octave>4</octave></pitch><duration>2</duration><tie type="stop"/></note>
                </part></measure></score-timewise>
                """);
            Assert.That(PianoSong.FindSongFolders(folder.FullName), Is.EqualTo(new[] { folder.FullName }));
            using var song = PianoSong.Prepare(folder.FullName);
            var hits = File.ReadLines(Directory.GetFiles(song.Directory, "*.osu").Single()).SkipWhile(s => s != "[HitObjects]").Skip(1).ToArray();
            Assert.That(hits, Has.Length.EqualTo(2));
            Assert.That(hits[0], Does.Contain(",192,0,128,0,1500:"));
            Assert.That(hits[1], Does.Contain(",192,0,1,0"));
            Assert.That(File.ReadAllBytes(Directory.GetFiles(song.Directory, "*.wav").Single()).Skip(44).Any(b => b != 0), Is.True);
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
