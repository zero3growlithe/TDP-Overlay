using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TdpOverlay.Models;

namespace TdpOverlay.Services
{
    public sealed class ProfileStore
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly ToolkitPaths _paths;
        private readonly object _sync = new object();
        private List<TdpProfile> _profiles = new List<TdpProfile>();
        private List<string> _recentIds = new List<string>();

        public ProfileStore(ToolkitPaths paths)
        {
            _paths = paths;
        }

        public string Notice { get; private set; } = string.Empty;

        public bool Loaded { get; private set; }

        public void Load()
        {
            lock (_sync)
            {
                Notice = string.Empty;
                List<TdpProfile> profiles = new List<TdpProfile>();
                List<string> recentIds = new List<string>();
                string storePath = _paths.ProfileStore;

                if (File.Exists(storePath))
                {
                    try
                    {
                        string text = File.ReadAllText(storePath, Encoding.UTF8);
                        StoreDocument? document = JsonSerializer.Deserialize<StoreDocument>(text, Options);
                        if (document == null || document.Version != 1 || document.Profiles == null)
                        {
                            throw new InvalidDataException("Unsupported profile database (version or Profiles missing).");
                        }
                        HashSet<string> seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (TdpProfile profile in document.Profiles)
                        {
                            if (!IsValid(profile, out string reason))
                            {
                                throw new InvalidDataException("Profile '" + (profile.Name ?? "?") + "': " + reason);
                            }
                            if (!seenIds.Add(profile.Id))
                            {
                                throw new InvalidDataException("Duplicate profile id " + profile.Id + ".");
                            }
                            profiles.Add(profile);
                        }
                        if (document.RecentProfileIds != null)
                        {
                            foreach (string id in document.RecentProfileIds)
                            {
                                if (!string.IsNullOrEmpty(id))
                                {
                                    recentIds.Add(id);
                                }
                            }
                        }
                    }
                    catch (Exception exception)
                    {
                        // Never silently replace a database that could not be read.
                        AppLog.Error("TDP_APP_PROFILES.json could not be loaded; the file was left untouched.", exception);
                        Notice = "The profile database could not be read (" + exception.Message +
                                 "). TDP_APP_PROFILES.json was left untouched; the backup is TDP_APP_PROFILES.json.bak.";
                        _profiles = new List<TdpProfile>();
                        _recentIds = new List<string>();
                        Loaded = false;
                        return;
                    }
                }
                else
                {
                    profiles = ImportLegacyPresets();
                }

                _profiles = profiles;
                _recentIds = recentIds;
                Loaded = true;
                NormaliseRecentIds();
            }
        }

        public List<TdpProfile> Snapshot()
        {
            lock (_sync)
            {
                List<TdpProfile> copy = new List<TdpProfile>();
                foreach (TdpProfile profile in _profiles)
                {
                    copy.Add(profile.Copy());
                }
                return copy;
            }
        }

        public List<string> RecentIdsSnapshot()
        {
            lock (_sync)
            {
                return new List<string>(_recentIds);
            }
        }

        public TdpProfile? Find(string id)
        {
            lock (_sync)
            {
                foreach (TdpProfile profile in _profiles)
                {
                    if (string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        return profile.Copy();
                    }
                }
                return null;
            }
        }

        /// <summary>App profiles, the app's default profile first, then alphabetical.</summary>
        public List<TdpProfile> ForApp(string appName, string appPath, string defaultProfileId)
        {
            lock (_sync)
            {
                List<TdpProfile> matches = new List<TdpProfile>();
                foreach (TdpProfile profile in _profiles)
                {
                    if (AppKeys.Matches(profile, appName, appPath))
                    {
                        matches.Add(profile.Copy());
                    }
                }
                matches.Sort(delegate(TdpProfile left, TdpProfile right)
                {
                    bool leftIsDefault = string.Equals(left.Id, defaultProfileId, StringComparison.OrdinalIgnoreCase);
                    bool rightIsDefault = string.Equals(right.Id, defaultProfileId, StringComparison.OrdinalIgnoreCase);
                    if (leftIsDefault != rightIsDefault)
                    {
                        return leftIsDefault ? -1 : 1;
                    }
                    return string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
                });
                return matches;
            }
        }

        /// <summary>Profiles used most recently, newest first, capped at nine like the toolkit menu.</summary>
        public List<TdpProfile> RecentProfiles(int limit)
        {
            lock (_sync)
            {
                List<TdpProfile> recent = new List<TdpProfile>();
                foreach (string id in _recentIds)
                {
                    TdpProfile? profile = null;
                    foreach (TdpProfile candidate in _profiles)
                    {
                        if (string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase))
                        {
                            profile = candidate;
                            break;
                        }
                    }
                    if (profile == null)
                    {
                        continue;
                    }
                    bool duplicate = false;
                    foreach (TdpProfile existing in recent)
                    {
                        if (string.Equals(existing.Id, profile.Id, StringComparison.OrdinalIgnoreCase))
                        {
                            duplicate = true;
                            break;
                        }
                    }
                    if (duplicate)
                    {
                        continue;
                    }
                    recent.Add(profile.Copy());
                    if (recent.Count >= limit)
                    {
                        break;
                    }
                }
                return recent;
            }
        }

        public List<TdpProfile> All()
        {
            lock (_sync)
            {
                List<TdpProfile> copy = new List<TdpProfile>();
                foreach (TdpProfile profile in _profiles)
                {
                    copy.Add(profile.Copy());
                }
                copy.Sort(delegate(TdpProfile left, TdpProfile right)
                {
                    int byApp = string.Compare(left.AppName, right.AppName, StringComparison.OrdinalIgnoreCase);
                    if (byApp != 0)
                    {
                        return byApp;
                    }
                    return string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
                });
                return copy;
            }
        }

        public bool NameIsTaken(string appName, string appPath, string name, string exceptId)
        {
            lock (_sync)
            {
                foreach (TdpProfile profile in _profiles)
                {
                    if (!AppKeys.Matches(profile, appName, appPath))
                    {
                        continue;
                    }
                    if (string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(profile.Id, exceptId, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public void AddOrUpdate(TdpProfile profile)
        {
            if (!IsValid(profile, out string reason))
            {
                throw new InvalidDataException(reason);
            }
            lock (_sync)
            {
                List<TdpProfile> previous = new List<TdpProfile>(_profiles);
                List<string> previousRecent = new List<string>(_recentIds);
                int index = _profiles.FindIndex(delegate(TdpProfile item)
                {
                    return string.Equals(item.Id, profile.Id, StringComparison.OrdinalIgnoreCase);
                });
                if (index >= 0)
                {
                    _profiles[index] = profile.Copy();
                }
                else
                {
                    _profiles.Add(profile.Copy());
                }
                try
                {
                    Save();
                }
                catch (Exception)
                {
                    _profiles = previous;
                    _recentIds = previousRecent;
                    throw;
                }
            }
        }

        public void Remove(string id)
        {
            lock (_sync)
            {
                List<TdpProfile> previous = new List<TdpProfile>(_profiles);
                _profiles.RemoveAll(delegate(TdpProfile item)
                {
                    return string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase);
                });
                _recentIds.RemoveAll(delegate(string item)
                {
                    return string.Equals(item, id, StringComparison.OrdinalIgnoreCase);
                });
                try
                {
                    Save();
                }
                catch (Exception)
                {
                    _profiles = previous;
                    throw;
                }
            }
        }

        public void RecordUse(string id)
        {
            lock (_sync)
            {
                List<string> previous = new List<string>(_recentIds);
                _recentIds.RemoveAll(delegate(string item)
                {
                    return string.Equals(item, id, StringComparison.OrdinalIgnoreCase);
                });
                _recentIds.Insert(0, id);
                try
                {
                    Save();
                }
                catch (Exception exception)
                {
                    _recentIds = previous;
                    AppLog.Error("Recent-profile history could not be saved.", exception);
                    throw;
                }
            }
        }

        public void Save()
        {
            lock (_sync)
            {
                StoreDocument document = new StoreDocument();
                document.Version = 1;
                document.Profiles = new List<TdpProfile>();
                foreach (TdpProfile profile in _profiles)
                {
                    document.Profiles.Add(profile.Copy());
                }
                document.RecentProfileIds = new List<string>(_recentIds);

                string storePath = _paths.ProfileStore;
                string folder = Path.GetDirectoryName(storePath) ?? string.Empty;
                if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                string json = JsonSerializer.Serialize(document, Options);
                string temporary = storePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] bytes = Utf8NoBom.GetBytes(json);
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(true);
                    }
                    if (File.Exists(storePath))
                    {
                        File.Replace(temporary, storePath, storePath + ".bak", true);
                    }
                    else
                    {
                        File.Move(temporary, storePath);
                    }
                }
                finally
                {
                    if (File.Exists(temporary))
                    {
                        try
                        {
                            File.Delete(temporary);
                        }
                        catch (Exception)
                        {
                            // Leftover temp file only.
                        }
                    }
                }
            }
        }

        public static bool IsValid(TdpProfile profile, out string reason)
        {
            reason = string.Empty;
            if (!Guid.TryParse(profile.Id, out Guid _))
            {
                reason = "the profile id is not a GUID.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(profile.AppName))
            {
                reason = "the app name is empty.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(profile.Name))
            {
                reason = "the profile name is empty.";
                return false;
            }
            if (profile.TdpWatts < 1 || profile.TdpWatts > 999)
            {
                reason = "TDP must be 1-999 W.";
                return false;
            }
            if (profile.CpuMHz < 0 || profile.CpuMHz > 10000)
            {
                reason = "CPU frequency must be 0-10000 MHz.";
                return false;
            }
            if (profile.GpuMHz < 0 || profile.GpuMHz > 3000)
            {
                reason = "GPU frequency must be 0-3000 MHz.";
                return false;
            }
            if (profile.GpuMHz > 0 && profile.GpuMHz < 200)
            {
                reason = "GPU frequency must be 0 or at least 200 MHz.";
                return false;
            }
            return true;
        }

        private void NormaliseRecentIds()
        {
            List<string> kept = new List<string>();
            foreach (string id in _recentIds)
            {
                bool exists = false;
                foreach (TdpProfile profile in _profiles)
                {
                    if (string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (exists)
                {
                    kept.Add(id);
                }
            }
            _recentIds = kept;
        }

        /// <summary>First launch: seed from the legacy TDP_PRESETS.CSV, exactly like the batch manager.</summary>
        private List<TdpProfile> ImportLegacyPresets()
        {
            List<TdpProfile> imported = new List<TdpProfile>();
            string csv = _paths.Combine("TDP_PRESETS.CSV");
            if (!File.Exists(csv))
            {
                return imported;
            }
            try
            {
                foreach (string line in File.ReadAllLines(csv))
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }
                    string[] parts = line.Split('|');
                    if (parts.Length != 4)
                    {
                        AppLog.Warn("Skipped invalid legacy preset: " + line);
                        continue;
                    }
                    int tdp = 0;
                    int cpu = 0;
                    int gpu = 0;
                    if (!int.TryParse(parts[1], out tdp))
                    {
                        AppLog.Warn("Skipped invalid legacy preset: " + line);
                        continue;
                    }
                    if (!string.Equals(parts[2], "D", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!int.TryParse(parts[2], out cpu))
                        {
                            AppLog.Warn("Skipped invalid legacy preset: " + line);
                            continue;
                        }
                    }
                    if (!string.Equals(parts[3], "D", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!int.TryParse(parts[3], out gpu))
                        {
                            AppLog.Warn("Skipped invalid legacy preset: " + line);
                            continue;
                        }
                    }
                    TdpProfile profile = new TdpProfile();
                    profile.Id = Guid.NewGuid().ToString();
                    profile.AppName = Regex.Replace(parts[0], @"(?i)\.exe$", string.Empty);
                    profile.AppPath = string.Empty;
                    profile.Name = "Imported preset";
                    profile.TdpWatts = tdp;
                    profile.CpuMHz = cpu;
                    profile.GpuMHz = gpu;
                    if (IsValid(profile, out string reason))
                    {
                        imported.Add(profile);
                    }
                    else
                    {
                        AppLog.Warn("Skipped invalid legacy preset: " + line + " (" + reason + ")");
                    }
                }
                if (imported.Count > 0)
                {
                    _profiles = imported;
                    _recentIds = new List<string>();
                    Save();
                    _profiles = new List<TdpProfile>();
                }
            }
            catch (Exception exception)
            {
                AppLog.Error("Legacy presets could not be imported.", exception);
            }
            return imported;
        }

        private sealed class StoreDocument
        {
            public int Version { get; set; }

            public List<TdpProfile>? Profiles { get; set; }

            public List<string>? RecentProfileIds { get; set; }
        }
    }
}
