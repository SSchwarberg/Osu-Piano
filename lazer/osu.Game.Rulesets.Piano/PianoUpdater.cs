using System;
using System.IO;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace osu.Game.Rulesets.Piano;

internal static class PianoUpdater
{
    internal const string Releases = "https://github.com/SSchwarberg/Osu-Piano/releases";
    internal static readonly Assembly Running = typeof(PianoRuleset).Assembly;
    internal static readonly string Installed = (Running.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                                                 ?? Running.GetName().Version!.ToString()).Split('+')[0];

    internal sealed record Release(string Tag, bool IsNewer)
    {
        public string Url => $"{Releases}/tag/{Tag}";
    }

    internal static async Task<Release?> Check()
    {
        var result = await PianoOnline.Client.GetFromJsonAsync<JsonElement>("releases/latest").ConfigureAwait(false);
        var latest = result.GetProperty("latest");
        if (latest.ValueKind == JsonValueKind.Null || latest.GetProperty("prerelease").GetBoolean())
            return null;

        return ParseRelease(latest.GetProperty("tag").GetString() ?? "", Installed);
    }

    // Only the stable tag comes from the configurable server. Always build the URL locally.
    internal static Release ParseRelease(string tag, string installed)
    {
        if (!Regex.IsMatch(tag, @"\A[vV]?[0-9]{1,5}(?:\.[0-9]{1,5}){1,3}\z"))
            throw new InvalidDataException("Invalid stable release tag.");

        static Version normalise(string text)
        {
            Version v = Version.Parse(text.TrimStart('v', 'V'));
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        }

        string[] current = installed.Split('-', 2);
        int comparison = normalise(tag).CompareTo(normalise(current[0]));
        return new Release(tag, comparison > 0 || (comparison == 0 && current.Length > 1));
    }
}
