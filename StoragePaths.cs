using System.IO;

namespace ThoughtFlow;

/// <summary>
/// Decides where chat history lives. ThoughtFlow keeps chats beside the app (portable use),
/// but when that folder can't be written to (for example under Program Files) it falls back
/// to the user's LocalAppData so saving never silently fails.
/// </summary>
internal static class StoragePaths
{
    public static string BesideApp(string appDirectory) => Path.Combine(appDirectory, "Chats", "conversations.json");

    /// <summary>Deliberately not one of the legacy LocalAppData paths, which the startup migration moves and deletes.</summary>
    public static string Fallback(string dataDirectory) => Path.Combine(dataDirectory, "History", "conversations.json");

    public static (string Path, bool IsFallback) ResolveConversationsFile(string appDirectory, string dataDirectory, Func<string, bool>? canWrite = null)
    {
        canWrite ??= CanWriteTo;
        var beside = BesideApp(appDirectory);
        return canWrite(System.IO.Path.GetDirectoryName(beside)!) ? (beside, false) : (Fallback(dataDirectory), true);
    }

    public static bool CanWriteTo(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var probe = System.IO.Path.Combine(directory, ".write-test-" + Guid.NewGuid().ToString("N"));
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
