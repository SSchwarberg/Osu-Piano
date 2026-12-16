using System;
using System.IO;
using System.Text.Json;

namespace osu.Game.Rulesets.Piano;

internal static class PianoProfiles
{
    private static readonly object gate = new();
    private static readonly string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Osu-Piano", "profiles.json");
    private static PianoLibrary? current;

    public static PianoLibrary Current
    {
        get
        {
            lock (gate)
            {
                if (current != null) return current;
                if (!File.Exists(path)) return current = PianoLibrary.Default;
                try
                {
                    var library = JsonSerializer.Deserialize<PianoLibrary>(File.ReadAllText(path));
                    library?.Validate();
                    return current = library == null ? PianoLibrary.Default : library.UpgradeStarters() with { OfflineMode = true };
                }
                catch (Exception error) when (error is IOException or JsonException or ArgumentException)
                {
                    osu.Framework.Logging.Logger.Error(error, "Could not load Piano profiles. Using starter profiles.");
                    return current = PianoLibrary.Default;
                }
            }
        }
    }

    public static void Save(PianoLibrary library)
    {
        library.Validate();
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, JsonSerializer.Serialize(library));
                File.Move(temp, path, true);
                current = library;
            }
            finally
            {
                File.Delete(temp);
            }
        }
    }
}
