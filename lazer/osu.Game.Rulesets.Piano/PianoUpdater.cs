using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace osu.Game.Rulesets.Piano;

internal sealed record PianoReleaseVersion(Version Number, int Stage, int Revision) : IComparable<PianoReleaseVersion>
{
    internal static PianoReleaseVersion Parse(string text)
    {
        var match = Regex.Match(text, @"\A[vV]?(\d{1,5}(?:\.\d{1,5}){1,3})(?:-(alpha|beta|rc)\.(\d{1,8}))?\z",
            RegexOptions.CultureInvariant);
        if (!match.Success)
            throw new InvalidDataException("Unsupported Piano release version.");
        var v = Version.Parse(match.Groups[1].Value);
        int stage = match.Groups[2].Value switch { "alpha" => 0, "beta" => 1, "rc" => 2, _ => 3 };
        return new(new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0)),
            stage, match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0);
    }

    public int CompareTo(PianoReleaseVersion? other) =>
        other == null ? 1 : (Number, Stage, Revision).CompareTo((other.Number, other.Stage, other.Revision));
}

internal static class PianoUpdater
{
    internal const string Filename = "osu.Game.Rulesets.Piano.dll";
    private const string repository = "SSchwarberg/Osu-Piano";
    private const int maxBytes = 80 * 1024 * 1024;
    private static readonly HttpClient github = new() { MaxResponseContentBufferSize = maxBytes, Timeout = TimeSpan.FromMinutes(2) };

    static PianoUpdater() => github.DefaultRequestHeaders.UserAgent.ParseAdd("osu-piano-updater/1");

    internal static readonly Assembly Running = typeof(PianoRuleset).Assembly;
    internal static readonly string Installed = (Running.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                                                 ?? Running.GetName().Version!.ToString()).Split('+')[0];
    internal static string? Ready { get; private set; }

    internal static bool IsInstalledAt(string path) =>
        string.Equals(Running.Location, path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
        && File.Exists(path) && new FileInfo(path).LinkTarget == null;

    internal static async Task<string?> Check(bool beta)
    {
        string channel = beta ? "beta" : "stable";
        var result = await PianoOnline.Client.GetFromJsonAsync<JsonElement>($"releases/latest?channel={channel}").ConfigureAwait(false);
        var latest = result.GetProperty("latest");
        if (latest.ValueKind == JsonValueKind.Null)
            return null;
        string tag = latest.GetProperty("tag").GetString()!;
        var version = PianoReleaseVersion.Parse(tag);
        if ((!beta && (version.Stage < 3 || latest.GetProperty("prerelease").GetBoolean())) ||
            version.CompareTo(PianoReleaseVersion.Parse(Installed)) <= 0)
            return null;
        if (latest.GetProperty("filename").GetString() != Filename)
            throw new InvalidDataException($"{tag} is available as a manual download on the Releases page.");
        return tag;
    }

    internal static Task Install(string path, string tag, bool beta) => InstallFromGitHub(path, tag, beta, github);

    internal static async Task InstallFromGitHub(string path, string tag, bool beta, HttpClient client)
    {
        var version = PianoReleaseVersion.Parse(tag);
        if (!IsInstalledAt(path) || version.CompareTo(PianoReleaseVersion.Parse(Installed)) <= 0)
            throw new InvalidOperationException("Only a newer release can replace the installed Piano DLL.");

        // The configurable score server can suggest a tag. Only GitHub can provide its asset and digest.
        var release = await client.GetFromJsonAsync<JsonElement>($"https://api.github.com/repos/{repository}/releases/tags/{tag}").ConfigureAwait(false);
        if (release.GetProperty("tag_name").GetString() != tag || release.GetProperty("draft").GetBoolean()
            || (!beta && (version.Stage < 3 || release.GetProperty("prerelease").GetBoolean())))
            throw new InvalidDataException("This release does not match your update channel.");

        var asset = release.GetProperty("assets").EnumerateArray().SingleOrDefault(a => a.GetProperty("name").GetString() == Filename);
        if (asset.ValueKind != JsonValueKind.Object || asset.GetProperty("state").GetString() != "uploaded"
            || !asset.TryGetProperty("digest", out var digest) || digest.GetString() is not { } hash
            || !Regex.IsMatch(hash, @"\Asha256:[a-fA-F0-9]{64}\z"))
            throw new InvalidDataException("GitHub has no verified Piano DLL for this release.");

        long size = asset.GetProperty("size").GetInt64();
        if (size is <= 0 or > maxBytes)
            throw new InvalidDataException("Unexpected DLL size.");
        var bytes = await client.GetByteArrayAsync($"https://github.com/{repository}/releases/download/{tag}/{Filename}").ConfigureAwait(false);
        if (bytes.LongLength != size || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash[7..], StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The downloaded DLL failed verification.");

        Replace(path, bytes, version);
        Ready = tag;
    }

    internal static void Replace(string path, byte[] bytes, PianoReleaseVersion expected)
    {
        // Serialize promotions across settings panels and concurrent lazer sessions.
        using var updateLock = new FileStream(path + ".update-lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (!IsInstalledAt(path) || readVersion(path) != PianoReleaseVersion.Parse(Installed))
            throw new IOException("The installed DLL changed. Restart osu! before updating.");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        string backup = temp + ".backup";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(true);
            }
            if (AssemblyName.GetAssemblyName(temp).Name != Running.GetName().Name || readVersion(temp) != expected)
                throw new InvalidDataException("The downloaded assembly does not match the release.");

            File.Copy(path, backup);
            File.Move(backup, path + ".previous", true);
            if (OperatingSystem.IsWindows())
                PianoWindowsReplace.Rename(temp, path);
            else
                File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp);
            File.Delete(backup);
        }
    }

    private static PianoReleaseVersion readVersion(string path) =>
        PianoReleaseVersion.Parse((FileVersionInfo.GetVersionInfo(path).ProductVersion ??
                                   AssemblyName.GetAssemblyName(path).Version!.ToString()).Split('+')[0]);
}
