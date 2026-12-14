namespace ALEFirewall.Core.Presets;

/// <summary>
/// One executable inside a preset, together with the rule name it should get
/// when the preset creates a block rule.
/// </summary>
public sealed record PresetEntry(string Executable, string RuleName);

/// <summary>
/// Known application families that can be blocked in one action.
/// </summary>
/// <remarks>
/// Kept as plain data so extending the list needs no code changes elsewhere.
/// Matching is by file name only (case-insensitive), which is what lets a scan
/// be a cheap name filter instead of a full signature check.
/// </remarks>
public sealed record AppPreset(
    string Id,
    string Name,
    string Description,
    IReadOnlyList<PresetEntry> Entries)
{
    /// <summary>
    /// Executable names to match during a scan.
    /// </summary>
    /// <remarks>
    /// Computed, never cached: <c>with { Entries = ... }</c> clones the record and
    /// would copy a cached array, so an edited list would silently keep matching
    /// the original names.
    /// </remarks>
    public IReadOnlyList<string> Executables =>
        Entries.Select(e => e.Executable).ToArray();

    /// <summary>Friendly rule name for a discovered path, based on its file name.</summary>
    /// <remarks>
    /// Exact-case matches win so entries that differ only in case (for example
    /// <c>Lightroom.exe</c> and <c>lightroom.exe</c>) still resolve to their own
    /// rule names; otherwise matching falls back to case-insensitive.
    /// </remarks>
    public string? RuleNameFor(string path)
    {
        var fileName = Path.GetFileName(path);
        return Entries
                   .FirstOrDefault(e => string.Equals(e.Executable, fileName, StringComparison.Ordinal))?
                   .RuleName
               ?? Entries
                   .FirstOrDefault(e => string.Equals(e.Executable, fileName, StringComparison.OrdinalIgnoreCase))?
                   .RuleName;
    }

    /// <summary>A copy of this preset with a different executable list.</summary>
    public AppPreset WithEntries(IReadOnlyList<PresetEntry> entries) =>
        this with { Entries = entries };
}

public static class Presets
{
    /// <summary>
    /// Adobe desktop applications. Blocking these stops the creative apps from
    /// phoning home / verifying licences while leaving the rest of the OS alone.
    /// </summary>
    public static AppPreset Adobe { get; } = new(
        "adobe",
        "Adobe 创意软件",
        "Photoshop、Illustrator、Premiere Pro 等 24 个程序",
        [
            new PresetEntry("Acrobat.exe", "Acrobat"),
            new PresetEntry("AfterFX.exe", "After Effects"),
            new PresetEntry("Animate.exe", "Animate"),
            new PresetEntry("Adobe Audition.exe", "Audition"),
            new PresetEntry("Adobe Bridge.exe", "Bridge"),
            new PresetEntry("Character Animator.exe", "Character Animator"),
            new PresetEntry("Adobe Dimension.exe", "Dimension"),
            new PresetEntry("Dreamweaver.exe", "Dreamweaver"),
            new PresetEntry("PhotoshopElementsOrganizer.exe", "Elements 2026 Organizer"),
            new PresetEntry("Illustrator.exe", "Illustrator"),
            new PresetEntry("InCopy.exe", "InCopy"),
            new PresetEntry("InDesign.exe", "InDesign"),
            new PresetEntry("Lightroom.exe", "Lightroom Classic"),
            new PresetEntry("lightroom.exe", "Lightroom"),
            new PresetEntry("Adobe Media Encoder.exe", "Media Encoder"),
            new PresetEntry("PhotoshopElementsEditor.exe", "Photoshop Elements 2026"),
            new PresetEntry("Photoshop.exe", "Photoshop"),
            new PresetEntry("PremiereElementsEditor.exe", "Premiere Elements 2026"),
            new PresetEntry("Adobe Premiere Pro.exe", "Premiere Pro"),
            new PresetEntry("Adobe Substance 3D Designer.exe", "Substance 3D Designer"),
            new PresetEntry("Adobe Substance 3D Modeler.exe", "Substance 3D Modeler"),
            new PresetEntry("Adobe Substance 3D Painter.exe", "Substance 3D Painter"),
            new PresetEntry("Adobe Substance 3D Sampler.exe", "Substance 3D Sampler"),
            new PresetEntry("Adobe Substance 3D Stager.exe", "Substance 3D Stager"),
        ]);

    public static IReadOnlyList<AppPreset> All { get; } = [Adobe];
}
