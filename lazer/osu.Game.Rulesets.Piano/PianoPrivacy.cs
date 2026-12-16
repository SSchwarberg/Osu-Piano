using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using osu.Framework.Logging;
using osu.Game.Online.API;

namespace osu.Game.Rulesets.Piano;

// A new grant starts a fresh upload queue. Neither legacy profiles nor old pending
// files constitute permission to publish a score, even on the same installation.
internal sealed record PianoSharing(int UserId, string Server, Guid Session, bool Live = false, Guid ReplaySession = default)
{
    internal bool AppliesTo(int id, string server) => id > 1 && UserId == id && Server == server && Session != Guid.Empty;
    internal bool Replays => ReplaySession != Guid.Empty;
}

internal static class PianoPrivacy
{
    private static readonly string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                       "Osu-Piano", "online-sharing.json");
    private static volatile PianoSharing? saved = read();
    internal static IAPIProvider? Account { private get; set; }
    internal static string Server => PianoOnline.Client.BaseAddress!.AbsoluteUri;
    internal static PianoSharing? Current
    {
        get
        {
            var api = Account;
            var grant = saved;
            return api?.IsLoggedIn == true && grant?.AppliesTo(api.LocalUser.Value.Id, Server) == true ? grant : null;
        }
    }

    private static PianoSharing? read()
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<PianoSharing>(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Logger.Error(e, "Could not read online settings. Online features are off.");
            return null;
        }
    }

    internal static void Save(PianoSharing? grant)
    {
        // Fail closed on a failed withdrawal, even for requests queued in memory.
        var old = saved;
        if (old != null && (grant == null || old.Live && !grant.Live || old.Replays && !grant.Replays))
            saved = null;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(grant));
            File.Move(temporary, path, true);
            saved = grant;
            if (old != null && old.Session != grant?.Session) PianoOnline.DiscardPending(old);
        }
        finally
        {
            Interlocked.Increment(ref PianoOnline.UploadRevision);
            File.Delete(temporary);
        }
    }
}
