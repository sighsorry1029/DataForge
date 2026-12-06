using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DataForge;

// Client manifests retain paths until disconnect. Reserve one byte per session, and
// only evict while we can also lock every other slot. OS locks expire on process exit.
internal sealed class MediaCache : IDisposable
{
    private const int Slots = 4096;
    private readonly int slot = Guid.NewGuid().GetHashCode() & (Slots - 1);
    private FileStream? lease;
    internal string Root { get; }

    internal MediaCache(string profileFallback)
    {
        try
        {
            string saves = Utils.GetSaveDataPath(FileHelpers.FileSource.Local);
            if (string.IsNullOrWhiteSpace(saves)) throw new IOException("No local save directory");
            Root = Path.GetFullPath(Path.Combine(saves, DataForgePlugin.ModName, "cache", "v1", "server-icons"));
            Directory.CreateDirectory(Root);
            lease = new FileStream(Path.Combine(Root, ".users"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.ReadWrite);
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    lease.Lock(slot, 1);
                    break;
                }
                catch (IOException) when (attempt < 7)
                {
                    slot = (slot + 1) % Slots;
                    System.Threading.Thread.Sleep(5);
                }
            }
        }
        catch (Exception ex)
        {
            Dispose();
            Root = profileFallback;
            DataForgePlugin.Log.LogDebug($"Shared server-icons cache unavailable, using profile storage: {ex.Message}");
        }
    }

    public void Dispose()
    {
        lease?.Dispose();
        lease = null;
    }

    internal static void Publish(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            try { File.Move(temp, path); }
            catch (IOException) when (File.Exists(path)) { File.Replace(temp, path, null); }
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception) { /* Retry stale temporary files during maintenance. */ }
        }
    }

    internal static void Touch(string path)
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            if (File.GetLastWriteTimeUtc(path) < now.AddHours(-12))
                File.SetLastWriteTimeUtc(path, now);
        }
        catch (Exception) { /* Recency is only an eviction hint. */ }
    }

    internal void Prune(HashSet<string> active, long maxBytes, int maxFiles)
    {
        if (lease == null) return;
        int tail = Slots - slot - 1;
        try
        {
            if (slot > 0) lease.Lock(0, slot);
            try
            {
                if (tail > 0) lease.Lock(slot + 1, tail);
                try { PruneFiles(active, maxBytes, maxFiles); }
                finally { if (tail > 0) lease.Unlock(slot + 1, tail); }
            }
            finally { if (slot > 0) lease.Unlock(0, slot); }
        }
        catch (Exception ex)
        {
            DataForgePlugin.Log.LogDebug($"Deferred server-icons cache cleanup: {ex.Message}");
        }
    }

    private void PruneFiles(HashSet<string> active, long maxBytes, int maxFiles)
    {
        DateTime now = DateTime.UtcNow;
        List<FileInfo> images = new();
        foreach (FileInfo file in new DirectoryInfo(Root).EnumerateFiles())
        {
            string name = file.Name;
            if (name.Length < 68 || !DataForgeIconProtocol.IsValidSha256(name.Substring(0, 64)) ||
                (file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            if (name.Substring(64) == ".png") images.Add(file);
            else if (name.Length == 105 && name.Substring(64, 5) == ".png." &&
                     name.EndsWith(".tmp", StringComparison.Ordinal) &&
                     Guid.TryParseExact(name.Substring(69, 32), "N", out _) && file.LastWriteTimeUtc < now.AddDays(-1)) file.Delete();
        }

        long bytes = images.Sum(file => file.Length);
        int count = images.Count;
        foreach (FileInfo file in images.OrderBy(file => file.LastWriteTimeUtc))
        {
            if (bytes <= maxBytes && count <= maxFiles && file.LastWriteTimeUtc >= now.AddDays(-90)) break;
            if (active.Contains(Path.GetFileNameWithoutExtension(file.Name))) continue;
            long length = file.Length;
            file.Delete();
            bytes -= length;
            count--;
        }
    }
}
