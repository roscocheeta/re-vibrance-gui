using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using ReVibranceGUI.Models;

namespace ReVibranceGUI.Services
{
    /// <summary>
    /// Portable representation of a game profile for sharing across machines.
    /// Intentionally omits local filesystem paths (ExePath) to protect user privacy.
    /// </summary>
    public sealed class PortableGameProfile
    {
        public string DisplayName { get; set; } = string.Empty;
        public string ExeName { get; set; } = string.Empty;
        public int VibranceLevel { get; set; } = 100;
        public string TargetDisplay { get; set; } = "Primary";
        public bool ChangeResolution { get; set; } = false;
        public string TargetResolution { get; set; } = string.Empty;
    }

    public sealed class ProfileBundle
    {
        public const int CurrentSchemaVersion = 1;

        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public DateTime ExportedAtUtc { get; set; } = DateTime.UtcNow;
        public List<PortableGameProfile> Profiles { get; set; } = new();
    }

    public sealed record ProfileImportResult(int AddedCount, int SkippedDuplicateCount, int DroppedInvalidCount);

    /// <summary>
    /// Exports and imports portable JSON game profile bundles with strict sanitization
    /// and atomic file writes.
    /// </summary>
    public static class ProfileSharingService
    {
        public const long MaxImportBytes = 2 * 1024 * 1024; // 2 MB DoS guard
        public const int MaxImportProfiles = 500;

        private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
        private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };

        private static readonly Regex ResolutionRegex = new(
            @"^\d{3,5}\s*x\s*\d{3,5}(\s*@\s*\d{1,4}\s*Hz)?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string ExportToJson(IEnumerable<GameProfile> profiles)
        {
            ArgumentNullException.ThrowIfNull(profiles);

            var bundle = new ProfileBundle
            {
                SchemaVersion = ProfileBundle.CurrentSchemaVersion,
                ExportedAtUtc = DateTime.UtcNow,
                Profiles = profiles
                    .Where(p => p != null && !string.IsNullOrWhiteSpace(p.ExeName))
                    .Select(p => new PortableGameProfile
                    {
                        DisplayName = p.DisplayName ?? p.ExeName,
                        ExeName = Path.GetFileName(p.ExeName.Trim()),
                        VibranceLevel = VibranceMath.ClampUi(p.VibranceLevel),
                        TargetDisplay = NormalizeTargetDisplay(p.TargetDisplay),
                        ChangeResolution = p.ChangeResolution,
                        TargetResolution = SanitizeResolution(p.TargetResolution)
                    })
                    .ToList()
            };

            return JsonSerializer.Serialize(bundle, WriteOptions);
        }

        /// <summary>
        /// Writes a portable profile bundle atomically via a temporary swap file.
        /// </summary>
        public static void ExportToFile(IEnumerable<GameProfile> profiles, string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);

            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = ExportToJson(profiles);
            string tempPath = path + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, path, overwrite: true);
        }

        public static (List<GameProfile> Profiles, int DroppedInvalidCount) ImportFromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new InvalidDataException("Profile file is empty.");
            }

            List<PortableGameProfile>? rawProfiles;
            using (var doc = JsonDocument.Parse(json))
            {
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    rawProfiles = JsonSerializer.Deserialize<List<PortableGameProfile>>(json, ReadOptions);
                }
                else if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    var bundle = JsonSerializer.Deserialize<ProfileBundle>(json, ReadOptions)
                        ?? throw new InvalidDataException("Invalid profile bundle format.");

                    if (bundle.SchemaVersion > ProfileBundle.CurrentSchemaVersion)
                    {
                        throw new InvalidDataException(
                            $"Unsupported profile schema version {bundle.SchemaVersion}. Please update ReVibranceGUI.");
                    }

                    rawProfiles = bundle.Profiles;
                }
                else
                {
                    throw new InvalidDataException("Profile file must be a JSON object or array.");
                }
            }

            if (rawProfiles == null)
            {
                throw new InvalidDataException("No profiles found in file.");
            }

            var sanitized = new List<GameProfile>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int droppedInvalid = 0;

            foreach (var item in rawProfiles.Take(MaxImportProfiles))
            {
                if (item == null || string.IsNullOrWhiteSpace(item.ExeName))
                {
                    droppedInvalid++;
                    continue;
                }

                // Strip any path segments so imported entries cannot inject UNC/directory paths
                string exeName = Path.GetFileName(item.ExeName.Trim());
                if (string.IsNullOrWhiteSpace(exeName))
                {
                    droppedInvalid++;
                    continue;
                }

                if (exeName.Length > 255) exeName = exeName[..255];

                string normalizedKey = VibranceAutomator.NormalizeProcessName(exeName);
                if (string.IsNullOrEmpty(normalizedKey) || !seen.Add(normalizedKey))
                {
                    droppedInvalid++;
                    continue;
                }

                string displayName = string.IsNullOrWhiteSpace(item.DisplayName) ? exeName : item.DisplayName.Trim();
                if (displayName.Length > 255) displayName = displayName[..255];

                string targetRes = SanitizeResolution(item.TargetResolution);
                bool changeRes = item.ChangeResolution && !string.IsNullOrEmpty(targetRes);

                sanitized.Add(new GameProfile
                {
                    DisplayName = displayName,
                    ExeName = exeName,
                    ExePath = string.Empty,
                    VibranceLevel = VibranceMath.ClampUi(item.VibranceLevel),
                    TargetDisplay = NormalizeTargetDisplay(item.TargetDisplay),
                    ChangeResolution = changeRes,
                    TargetResolution = targetRes
                });
            }

            return (sanitized, droppedInvalid);
        }

        public static (List<GameProfile> Profiles, int DroppedInvalidCount) ImportFromFile(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);

            var info = new FileInfo(path);
            if (!info.Exists)
            {
                throw new FileNotFoundException("Profile file not found.", path);
            }

            if (info.Length > MaxImportBytes)
            {
                throw new InvalidDataException($"Profile file exceeds the {MaxImportBytes / (1024 * 1024)} MB size limit.");
            }

            string json = File.ReadAllText(path);
            return ImportFromJson(json);
        }

        public static ProfileImportResult MergeInto(IList<GameProfile> existing, IEnumerable<GameProfile> incoming, int droppedInvalidCount = 0)
        {
            ArgumentNullException.ThrowIfNull(existing);
            ArgumentNullException.ThrowIfNull(incoming);

            var existingKeys = new HashSet<string>(
                existing.Select(p => VibranceAutomator.NormalizeProcessName(p.ExeName)),
                StringComparer.OrdinalIgnoreCase);

            int added = 0;
            int skipped = 0;

            foreach (var profile in incoming)
            {
                string key = VibranceAutomator.NormalizeProcessName(profile.ExeName);
                if (string.IsNullOrEmpty(key) || !existingKeys.Add(key))
                {
                    skipped++;
                    continue;
                }

                existing.Add(profile);
                added++;
            }

            return new ProfileImportResult(added, skipped, droppedInvalidCount);
        }

        private static string NormalizeTargetDisplay(string? targetDisplay) =>
            string.Equals(targetDisplay, "All", StringComparison.OrdinalIgnoreCase) ? "All" : "Primary";

        private static string SanitizeResolution(string? resolution)
        {
            if (string.IsNullOrWhiteSpace(resolution)) return string.Empty;
            string trimmed = resolution.Trim();
            return trimmed.Length <= 50 && ResolutionRegex.IsMatch(trimmed) ? trimmed : string.Empty;
        }
    }
}
