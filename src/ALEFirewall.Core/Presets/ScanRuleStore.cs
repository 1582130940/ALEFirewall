using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace ALEFirewall.Core.Presets
{
    /// <summary>
    /// Persists the user's editable list of executables to scan for and block.
    /// </summary>
    /// <remarks>
    /// Stored per user under <c>%LOCALAPPDATA%\ALEFirewall\scan-rules.json</c>. The
    /// file is plain text on purpose: it is easy to back up, diff or share, and it
    /// keeps the app stateless with respect to the WFP store (which is the source
    /// of truth for what is currently blocked).
    ///
    /// A missing or corrupt file falls back to <see cref="Presets.Adobe"/> rather
    /// than failing, so the feature always works out of the box.
    /// </remarks>
    public sealed class ScanRuleStore
    {
        private const int CurrentVersion = 2;

        /// <summary>Executables shipped as the built-in list in version 1.0.0.</summary>
        private static readonly string[] LegacyDefaultExecutables =
        [
            "Photoshop.exe", "Illustrator.exe", "InDesign.exe", "Adobe Premiere Pro.exe",
            "AfterFX.exe", "Lightroom.exe", "Adobe XD.exe", "Animate.exe", "Audition.exe",
            "Adobe Bridge.exe", "Dimension.exe", "Adobe Substance 3D Painter.exe",
            "Adobe Substance 3D Designer.exe", "Adobe Media Encoder.exe",
        ];

        private ScanRuleStore(string filePath, IReadOnlyList<PresetEntry> entries)
        {
            FilePath = filePath;
            Entries = entries;
        }

        /// <summary>Where the editable list lives on disk.</summary>
        public string FilePath { get; }

        public IReadOnlyList<PresetEntry> Entries { get; }

        public static string DefaultPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ALEFirewall",
            "scan-rules.json");

        /// <summary>Loads the saved list, or the built-in defaults when there is none.</summary>
        public static ScanRuleStore Load(string? path = null)
        {
            var filePath = path ?? DefaultPath;
            Payload? payload = null;
            List<PresetEntry>? entries = null;

            try
            {
                if (File.Exists(filePath))
                {
                    var serializer = new DataContractJsonSerializer(typeof(Payload));

                    using (var stream = File.OpenRead(filePath))
                    using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                    {
                        // Notepad and PowerShell often save UTF-8 with a BOM; strip it
                        // before handing the text to DataContractJsonSerializer.
                        var json = reader.ReadToEnd();
                        using (var jsonStream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                        {
                            payload = serializer.ReadObject(jsonStream) as Payload;
                        }
                    }

                    entries = payload?.Entries?
                        .Where(e => !string.IsNullOrWhiteSpace(e.Executable))
                        .Select(e => new PresetEntry(
                            e.Executable!.Trim(),
                            string.IsNullOrWhiteSpace(e.RuleName)
                                ? Path.GetFileNameWithoutExtension(e.Executable)
                                : e.RuleName!.Trim()))
                        .ToList();
                }
            }
            catch (Exception ex) when (ex is SerializationException
                                       || ex is IOException
                                       || ex is UnauthorizedAccessException
                                       || ex is System.Xml.XmlException)
            {
                // Corrupt or unreadable file: fall through to the built-in list.
                entries = null;
            }

            if (entries == null || entries.Count == 0)
            {
                return new ScanRuleStore(filePath, Presets.Adobe.Entries);
            }

            // An untouched list from the previous version is upgraded to the
            // expanded built-in defaults; customised lists stay as they are.
            // The file handle is already closed here so the rewrite can proceed.
            if (payload != null && payload.Version < CurrentVersion && IsLegacyDefault(entries))
            {
                var upgraded = Presets.Adobe.Entries;
                try
                {
                    new ScanRuleStore(filePath, upgraded).Save(upgraded);
                }
                catch
                {
                    // Saving is best effort; the new list is still used.
                }

                return new ScanRuleStore(filePath, upgraded);
            }

            return new ScanRuleStore(filePath, entries);
        }

        private static bool IsLegacyDefault(IReadOnlyList<PresetEntry> entries)
        {
            if (entries.Count != LegacyDefaultExecutables.Length)
            {
                return false;
            }

            var names = new HashSet<string>(
                entries.Select(e => e.Executable),
                StringComparer.OrdinalIgnoreCase);
            return LegacyDefaultExecutables.All(names.Contains);
        }

        public void Save(IReadOnlyList<PresetEntry> entries)
        {
            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var payload = new Payload
            {
                Version = CurrentVersion,
                Entries = entries
                    .Where(e => !string.IsNullOrWhiteSpace(e.Executable))
                    .Select(e => new EntryDto
                    {
                        Executable = e.Executable.Trim(),
                        RuleName = string.IsNullOrWhiteSpace(e.RuleName) ? null : e.RuleName!.Trim(),
                    })
                    .ToList(),
            };

            // Written through a temp file so a crash mid-write cannot leave a
            // half-serialized list behind.
            var temp = FilePath + ".tmp";
            var serializer = new DataContractJsonSerializer(typeof(Payload));

            try
            {
                using (var stream = File.Create(temp))
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(stream, Encoding.UTF8, ownsStream: false, indent: true))
                {
                    serializer.WriteObject(writer, payload);
                    writer.Flush();
                }

                if (File.Exists(FilePath))
                {
                    File.Replace(temp, FilePath, null);
                }
                else
                {
                    File.Move(temp, FilePath);
                }
            }
            finally
            {
                if (File.Exists(temp))
                {
                    try
                    {
                        File.Delete(temp);
                    }
                    catch
                    {
                        // Best-effort cleanup; the saved file is already in place.
                    }
                }
            }
        }

        /// <summary>Restores the built-in list and rewrites the file.</summary>
        public ScanRuleStore Reset()
        {
            Save(Presets.Adobe.Entries);
            return new ScanRuleStore(FilePath, Presets.Adobe.Entries);
        }

        /// <summary>The preset the scanner should use right now.</summary>
        public AppPreset ToPreset() => Presets.Adobe.WithEntries(Entries);

        [DataContract]
        private sealed class Payload
        {
            [DataMember(Name = "version", Order = 0)]
            public int Version { get; set; }

            [DataMember(Name = "entries", Order = 1)]
            public List<EntryDto> Entries { get; set; } = new List<EntryDto>();
        }

        [DataContract]
        private sealed class EntryDto
        {
            [DataMember(Name = "executable", Order = 0)]
            public string? Executable { get; set; }

            [DataMember(Name = "ruleName", Order = 1, EmitDefaultValue = false)]
            public string? RuleName { get; set; }
        }
    }
}
