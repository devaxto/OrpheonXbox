// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using Windows.Data.Json;
using Windows.Storage;

namespace Orpheon.Xbox
{
    /// <summary>Installed extensions received via Pass (same package.zip layout as Android).</summary>
    internal static class ExtensionRegistry
    {
        private static string RootPath => Path.Combine(ApplicationData.Current.LocalFolder.Path, "extensions");

        public static IReadOnlyList<ExtensionInfo> List()
        {
            try
            {
                var registry = Path.Combine(RootPath, "registry.json");
                if (!File.Exists(registry))
                    return Array.Empty<ExtensionInfo>();
                var root = JsonObject.Parse(File.ReadAllText(registry));
                if (!root.ContainsKey("extensions") || root["extensions"].ValueType != JsonValueType.Array)
                    return Array.Empty<ExtensionInfo>();
                var list = new List<ExtensionInfo>();
                foreach (var value in root["extensions"].GetArray())
                {
                    if (value.ValueType != JsonValueType.Object)
                        continue;
                    var o = value.GetObject();
                    var id = o.GetNamedString("id", "");
                    if (string.IsNullOrWhiteSpace(id))
                        continue;
                    var name = ReadManifestName(id) ?? id;
                    var enabled = o.GetNamedBoolean("enabled", true);
                    var granted = o.ContainsKey("granted") && o["granted"].ValueType == JsonValueType.Array
                        ? o["granted"].GetArray().Count + " grants"
                        : "installed";
                    list.Add(new ExtensionInfo(id, name, enabled, granted));
                }
                return list;
            }
            catch
            {
                return Array.Empty<ExtensionInfo>();
            }
        }

        public static bool HasAudioSource()
        {
            return List().Any(e => e.Enabled);
        }

        public static void ApplyPassPayload(JsonObject root)
        {
            Directory.CreateDirectory(RootPath);
            if (root.ContainsKey("extensionFiles") && root["extensionFiles"].ValueType == JsonValueType.Object)
            {
                var files = root["extensionFiles"].GetObject();
                var fresh = Path.Combine(ApplicationData.Current.LocalFolder.Path, "extensions.passing");
                if (Directory.Exists(fresh))
                    Directory.Delete(fresh, true);
                Directory.CreateDirectory(fresh);
                foreach (var key in files)
                {
                    var relative = key.Key.Replace('/', Path.DirectorySeparatorChar);
                    if (relative.Contains(".."))
                        continue;
                    var target = Path.Combine(fresh, relative);
                    var dir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                    var bytes = Convert.FromBase64String(key.Value.GetString());
                    File.WriteAllBytes(target, bytes);
                }
                if (Directory.Exists(RootPath))
                    Directory.Delete(RootPath, true);
                Directory.Move(fresh, RootPath);
                return;
            }

            if (!root.ContainsKey("extensions") || root["extensions"].ValueType != JsonValueType.Array)
                return;

            var entries = new JsonArray();
            foreach (var value in root["extensions"].GetArray())
            {
                if (value.ValueType != JsonValueType.Object)
                    continue;
                var o = value.GetObject();
                var id = o.GetNamedString("id", "");
                var zipB64 = o.GetNamedString("packageZip", "");
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(zipB64))
                    continue;
                var folder = Path.Combine(RootPath, id);
                Directory.CreateDirectory(folder);
                var zipPath = Path.Combine(folder, "package.zip");
                File.WriteAllBytes(zipPath, Convert.FromBase64String(zipB64));
                TryExtractPackage(zipPath, folder);
                if (o.ContainsKey("storage") && o["storage"].ValueType == JsonValueType.String)
                    File.WriteAllText(Path.Combine(folder, "storage.json"), o["storage"].GetString());
                if (o.ContainsKey("settings") && o["settings"].ValueType == JsonValueType.String)
                    File.WriteAllText(Path.Combine(folder, "settings.json"), o["settings"].GetString());
                entries.Add(o);
            }
            var registry = new JsonObject();
            registry["extensions"] = entries;
            File.WriteAllText(Path.Combine(RootPath, "registry.json"), registry.Stringify());
        }

        private static string ReadManifestName(string id)
        {
            try
            {
                var path = Path.Combine(RootPath, id, "manifest.json");
                if (!File.Exists(path))
                {
                    var zip = Path.Combine(RootPath, id, "package.zip");
                    if (File.Exists(zip))
                        TryExtractPackage(zip, Path.Combine(RootPath, id));
                }
                if (!File.Exists(path))
                    return null;
                var o = JsonObject.Parse(File.ReadAllText(path));
                return o.GetNamedString("name", id);
            }
            catch
            {
                return null;
            }
        }

        private static void TryExtractPackage(string zipPath, string folder)
        {
            try
            {
                using (var zip = ZipFile.OpenRead(zipPath))
                {
                    foreach (var entry in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name))
                            continue;
                        var dest = Path.Combine(folder, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
                        if (!dest.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                            continue;
                        var dir = Path.GetDirectoryName(dest);
                        if (!string.IsNullOrEmpty(dir))
                            Directory.CreateDirectory(dir);
                        entry.ExtractToFile(dest, true);
                    }
                }
            }
            catch
            {
                // Keep the zip; manifest may still be readable later.
            }
        }
    }
}
