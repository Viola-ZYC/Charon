namespace Charon.Core.Models;

public sealed class AppSettings
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint VkSpace = 0x20;

    public string StorageRootPath { get; set; } = string.Empty;
    public int LargeFileThresholdMb { get; set; } = 100;
    public bool AutoRemoveAfterDragOut { get; set; } = false;
    public bool IsPinned { get; set; } = false;
    public bool LaunchOnStartup { get; set; } = false;
    public DockEdge DockEdge { get; set; } = DockEdge.Right;
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = 368;
    public double WindowHeight { get; set; } = 640;
    public double OrbLeft { get; set; } = double.NaN;
    public double OrbTop { get; set; } = double.NaN;
    public DockEdge OrbDockEdge { get; set; } = DockEdge.Right;
    public uint HotkeyModifiers { get; set; } = ModAlt;
    public uint HotkeyVirtualKey { get; set; } = VkSpace;

    public static string DefaultLocalAppDataRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Charon");

    public static string SettingsAnchorFilePath =>
        Path.Combine(DefaultLocalAppDataRoot, "settings.json");

    public string ResolveStorageRoot() =>
        string.IsNullOrWhiteSpace(StorageRootPath) ? DefaultLocalAppDataRoot : StorageRootPath.Trim();

    public string ResolveCacheDirectory() =>
        Path.Combine(ResolveStorageRoot(), "Cache");

    public string ResolveRecordsFilePath() =>
        Path.Combine(ResolveStorageRoot(), "records.json");

    public long LargeFileThresholdBytes =>
        Math.Max(1L, LargeFileThresholdMb) * 1024L * 1024L;

    public string FormatHotkeyDisplay()
    {
        var parts = new List<string>(4);
        if ((HotkeyModifiers & ModControl) != 0) parts.Add("Ctrl");
        if ((HotkeyModifiers & ModAlt) != 0) parts.Add("Alt");
        if ((HotkeyModifiers & ModShift) != 0) parts.Add("Shift");
        if ((HotkeyModifiers & ModWin) != 0) parts.Add("Win");
        parts.Add(FormatVirtualKey(HotkeyVirtualKey));
        return string.Join(" + ", parts);
    }

    public static string FormatVirtualKey(uint vk) => vk switch
    {
        0x20 => "Space",
        0x09 => "Tab",
        0xC0 => "`",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x7B => $"F{vk - 0x6F}",
        _ => $"0x{vk:X2}"
    };
}
