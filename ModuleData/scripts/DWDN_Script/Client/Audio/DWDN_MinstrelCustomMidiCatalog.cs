#if !SERVER
using System;
using DWDN_Script.Common.Minstrel;
using System.Collections.Generic;
using System.IO;

namespace DWDN_Script.Client.Audio
{
    public sealed class DWDN_MinstrelTrackInfo
    {
        public string Id { get; internal set; }
        public string Title { get; internal set; }
        public string RelativeFile { get; internal set; }
        public string FullPath { get; internal set; }
        public int Program { get; internal set; }
        public bool OverrideProgram { get; internal set; }
        public float Volume { get; internal set; }
        public bool Loop { get; internal set; }
        public DWDN_MidiSong Song { get; internal set; }
    }

    public sealed class DWDN_CustomMidiEntry
    {
        public string Id { get; internal set; }
        public string Title { get; internal set; }
        public string FilePath { get; internal set; }
        public string SourceLabel { get; internal set; }
        public bool IsValid { get; internal set; }
        public string ErrorMessage { get; internal set; }
        public double DurationSeconds { get; internal set; }
    }

    public sealed class DWDN_CustomMidiLoadResult
    {
        public bool Success { get; private set; }
        public string ErrorMessage { get; private set; }
        public DWDN_MinstrelTrackInfo Track { get; private set; }

        public static DWDN_CustomMidiLoadResult Ok(DWDN_MinstrelTrackInfo track)
        {
            return new DWDN_CustomMidiLoadResult
            {
                Success = true,
                ErrorMessage = string.Empty,
                Track = track
            };
        }

        public static DWDN_CustomMidiLoadResult Fail(string errorMessage)
        {
            return new DWDN_CustomMidiLoadResult
            {
                Success = false,
                ErrorMessage = errorMessage ?? "Не удалось загрузить MIDI-файл.",
                Track = null
            };
        }
    }

    /// <summary>
    /// Scans and safely validates user-supplied .mid/.midi files from:
    ///   1) Documents\Mount and Blade II Bannerlord\Configs\DWDN_Minstrel\
    ///   2) ModuleData\Audio\CustomMidi\
    /// Invalid or corrupted MIDI files (such as duplicated MTrkMTrk headers) are never allowed to crash.
    /// </summary>
    public static class DWDN_MinstrelCustomMidiCatalog
    {
        public const int MaxScannedFiles = 200;

        public static string GetDocumentsMidiDirectory()
        {
            try
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(docs))
                {
                    return Path.Combine(docs, "Mount and Blade II Bannerlord", "Configs", "DWDN_Minstrel");
                }
            }
            catch
            {
            }
            return string.Empty;
        }

        internal static string FormatMenuTitle(string title, bool isCustom) =>
            isCustom ? "[Custom] " + title : title;

        internal static bool MatchesMenuSearch(string taggedTitle, string query) =>
            (taggedTitle ?? string.Empty).IndexOf((query ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase) >= 0;

        public static string GetModuleCustomMidiDirectory(string moduleRoot)
        {
            if (string.IsNullOrEmpty(moduleRoot)) return string.Empty;
            return Path.Combine(moduleRoot, "ModuleData", "Audio", "CustomMidi");
        }

        public static List<DWDN_CustomMidiEntry> ScanDefaultDirectories(string moduleRoot, bool ensureDocumentsFolder = false)
        {
            string docsDir = GetDocumentsMidiDirectory();
            if (ensureDocumentsFolder && !string.IsNullOrEmpty(docsDir))
            {
                try
                {
                    if (!Directory.Exists(docsDir))
                    {
                        Directory.CreateDirectory(docsDir);
                    }
                }
                catch
                {
                }
            }

            string modCustomDir = GetModuleCustomMidiDirectory(moduleRoot);
            var dirs = new List<KeyValuePair<string, string>>(2);
            if (!string.IsNullOrEmpty(docsDir))
            {
                dirs.Add(new KeyValuePair<string, string>(docsDir, "Documents"));
            }
            if (!string.IsNullOrEmpty(modCustomDir))
            {
                dirs.Add(new KeyValuePair<string, string>(modCustomDir, "CustomMidi"));
            }

            return ScanDirectories(dirs, validateFiles: true, maxFiles: MaxScannedFiles);
        }

        public static List<DWDN_CustomMidiEntry> ScanDirectories(
            IEnumerable<KeyValuePair<string, string>> labeledDirectories,
            bool validateFiles = true,
            int maxFiles = MaxScannedFiles)
        {
            var results = new List<DWDN_CustomMidiEntry>();
            if (labeledDirectories == null || maxFiles <= 0)
            {
                return results;
            }

            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var pair in labeledDirectories)
            {
                if (results.Count >= maxFiles) break;

                string dirPath = pair.Key;
                string sourceLabel = string.IsNullOrEmpty(pair.Value) ? "Custom" : pair.Value;
                if (string.IsNullOrEmpty(dirPath) || !Directory.Exists(dirPath))
                {
                    continue;
                }

                string[] files;
                try
                {
                    files = Directory.GetFiles(dirPath, "*.*", SearchOption.TopDirectoryOnly);
                }
                catch
                {
                    continue;
                }

                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < files.Length && results.Count < maxFiles; i++)
                {
                    string file = files[i];
                    if (!IsSupportedMidiExtension(file))
                    {
                        continue;
                    }

                    string fullPath;
                    try
                    {
                        fullPath = Path.GetFullPath(file);
                    }
                    catch
                    {
                        fullPath = file;
                    }

                    if (!seenPaths.Add(fullPath))
                    {
                        continue;
                    }

                    string title = Path.GetFileNameWithoutExtension(file);
                    var entry = new DWDN_CustomMidiEntry
                    {
                        Id = "custom:" + Path.GetFileName(file),
                        Title = string.IsNullOrEmpty(title) ? Path.GetFileName(file) : title,
                        FilePath = fullPath,
                        SourceLabel = sourceLabel,
                        IsValid = true,
                        ErrorMessage = string.Empty,
                        DurationSeconds = 0.0
                    };

                    if (validateFiles)
                    {
                        DWDN_MidiParseResult parsed = DWDN_MidiParser.TryParseFile(fullPath);
                        if (parsed.Success && parsed.Song != null)
                        {
                            entry.IsValid = true;
                            entry.DurationSeconds = parsed.Song.DurationSeconds;
                        }
                        else
                        {
                            entry.IsValid = false;
                            entry.ErrorMessage = string.IsNullOrEmpty(parsed.ErrorMessage)
                                ? "Файл MIDI повреждён или имеет неподдерживаемый формат."
                                : parsed.ErrorMessage;
                        }
                    }

                    results.Add(entry);
                }
            }

            return results;
        }

        public static DWDN_CustomMidiLoadResult TryLoadTrack(
            string filePath,
            int program = DWDN_MinstrelConstants.DefaultLuteProgram,
            bool loop = false)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return DWDN_CustomMidiLoadResult.Fail("Путь к MIDI-файлу не указан.");
            }

            DWDN_MidiParseResult parsed = DWDN_MidiParser.TryParseFile(filePath);
            if (!parsed.Success || parsed.Song == null)
            {
                string fileName = Path.GetFileName(filePath);
                return DWDN_CustomMidiLoadResult.Fail(
                    string.Format("Ошибка чтения '{0}': {1}", fileName, parsed.ErrorMessage));
            }

            string title = Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrEmpty(title))
            {
                title = Path.GetFileName(filePath);
            }

            var track = new DWDN_MinstrelTrackInfo
            {
                Id = "custom:" + Path.GetFileName(filePath),
                Title = title,
                RelativeFile = Path.GetFileName(filePath),
                FullPath = filePath,
                Program = program < 0 ? 0 : (program > 127 ? 127 : program),
                OverrideProgram = true,
                Volume = 1.0f,
                Loop = loop,
                Song = parsed.Song
            };

            return DWDN_CustomMidiLoadResult.Ok(track);
        }

        public static bool IsSupportedMidiExtension(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string ext = Path.GetExtension(path);
            return string.Equals(ext, ".mid", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".midi", StringComparison.OrdinalIgnoreCase);
        }
    }
}
#endif
