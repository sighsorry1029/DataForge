using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace DataForge;

// Cache only a receipt for a completed compact export. Never load game state,
// overrides or YAML from the cache.
internal static class ReferenceCache
{
    internal static bool Write(string path, string cacheDirectory, bool force, string header,
        IReadOnlyList<(string Owner, object Entry)> entries, Func<string> serialize)
    {
        string? receipt = null;
        string? input = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(cacheDirectory))
            {
                receipt = Path.Combine(cacheDirectory, "DataForge", Path.GetFileName(path) + ".sha256");
                input = Fingerprint(header, entries);
                if (!force && File.Exists(path) && File.Exists(receipt))
                {
                    string stored = File.ReadAllText(receipt);
                    if (stored.StartsWith(input, StringComparison.Ordinal) &&
                        stored == input + OutputHash(File.ReadAllText(path))) return false;
                }
            }
        }
        catch (Exception)
        {
            // Unsupported projection or inaccessible cache. Keep normal generation available.
            input = null;
        }

        string text = header + serialize();
        bool changed = GeneratedArtifactWriter.WriteTextIfChanged(path, text);
        if (input != null && receipt != null)
        {
            try
            {
                GeneratedArtifactWriter.WriteTextIfChanged(receipt, input + OutputHash(text));
            }
            catch (Exception)
            {
                // A missing, stale or partial receipt is a miss on the next run.
            }
        }
        return changed;
    }

    private static string OutputHash(string text)
    {
        using var sha = SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(text)));
    }

    private static string Fingerprint(string header, IReadOnlyList<(string Owner, object Entry)> entries)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, new UTF8Encoding(false, true));
        writer.Write(typeof(ReferenceCache).Module.ModuleVersionId.ToByteArray());
        writer.Write(CultureInfo.CurrentCulture.Name);
        writer.Write(header);
        writer.Write(entries.Count);
        var fields = new Dictionary<Type, List<FieldInfo>>();
        foreach (var row in entries)
        {
            writer.Write(row.Owner);
            WriteValue(row.Entry, 0);
        }
        writer.Flush();
        using var sha = SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(buffer.GetBuffer(), 0, (int)buffer.Length));

        // Hash the ordered, pruned DTOs that will actually be serialized. Include
        // inherited fields and converter-only state such as UpgradeResource.
        void WriteValue(object? value, int depth)
        {
            if (depth > 32) throw new NotSupportedException();
            switch (value)
            {
                case null: writer.Write((byte)0); return;
                case string s: writer.Write((byte)1); writer.Write(s); return;
                case int i: writer.Write((byte)2); writer.Write(i); return;
                case float f: writer.Write((byte)3); writer.Write(f); return;
                case bool b: writer.Write((byte)4); writer.Write(b); return;
                case IDictionary<string, string> map:
                    writer.Write((byte)5);
                    writer.Write(map.Count);
                    foreach (var pair in map)
                    {
                        writer.Write(pair.Key);
                        WriteValue(pair.Value, depth + 1);
                    }
                    return;
                case IList list:
                    writer.Write((byte)6);
                    writer.Write(list.Count);
                    foreach (var item in list) WriteValue(item, depth + 1);
                    return;
            }

            var type = value.GetType();
            if (!fields.TryGetValue(type, out var members))
            {
                members = new List<FieldInfo>();
                for (var t = type; t != typeof(object); t = t.BaseType)
                {
                    if (t == null || t.Assembly != typeof(ReferenceCache).Assembly || t.Namespace != "DataForge")
                        throw new NotSupportedException();
                    members.AddRange(t.GetFields(BindingFlags.Instance | BindingFlags.DeclaredOnly |
                        BindingFlags.Public | BindingFlags.NonPublic));
                }
                members.Sort((a, b) => a.MetadataToken.CompareTo(b.MetadataToken));
                fields.Add(type, members);
            }
            writer.Write((byte)7);
            writer.Write(type.FullName!);
            foreach (var member in members) WriteValue(member.GetValue(value), depth + 1);
        }
    }
}
