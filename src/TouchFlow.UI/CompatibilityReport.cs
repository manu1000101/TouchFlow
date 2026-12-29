using System.Text;
using Microsoft.Win32;
using TouchFlow.Core;
using TouchFlow.GestureEngine;

namespace TouchFlow.UI;

public enum Support { Yes, Limited, No }
public sealed record Capability(string Name, Support Level, string Detail)
{
    public string LevelText => L.T(Level switch { Support.Yes => "Supported", Support.Limited => "Limited", _ => "Not available" });
}

/// <summary>Probes this machine; states only what was measured.</summary>
public static class CompatibilityReport
{
    public static IReadOnlyList<Capability> Capabilities(AppHost host)
    {
        var list = new List<Capability>();
        var pads = TouchpadEngine.Detect();
        if (pads.Count == 0)
            list.Add(new(L.T("Trackpad input"), Support.No, L.T("Windows reports no precision trackpad. Turn on keyboard shortcuts in Settings instead.")));
        foreach (var p in pads)
            list.Add(new(L.T("Trackpad input"), p.MaxContactsPerReport >= 2 && p.SizeKnown ? Support.Yes : Support.Limited,
                string.Format(L.T("{0} fingers, {1} × {2} mm"), p.MaxContactsPerReport, Math.Round(p.Size.WidthMm), Math.Round(p.Size.HeightMm))
                + (p.SizeKnown ? "" : ". " + L.T("The driver hides the real size, so distances are estimates."))));

        try { list.Add(new(L.T("Volume"), Support.Yes, host.Volume.DeviceName)); }
        catch (Exception) { list.Add(new(L.T("Volume"), Support.No, L.T("No audio output"))); }

        var monitors = host.Brightness.GetMonitors();
        foreach (var m in monitors)
            list.Add(new(L.T("Brightness"), m.Supported ? Support.Yes : Support.No,
                (m.IsInternal ? L.T("Built-in display") : m.Name) + (m.Supported ? $", {m.Percent}%" : ". " + L.T("Doesn't allow software brightness control"))));
        if (monitors.Count == 0) list.Add(new(L.T("Brightness"), Support.No, L.T("No display allows software brightness control")));

        list.Add(new(L.T("Media control"), Support.Limited, L.T("Works with players that report to Windows. Each site or player decides whether seeking is allowed.")));
        list.Add(new(L.T("App switching"), Support.Yes, L.T("Apps running as administrator can't be controlled unless TouchFlow is too.")));
        return list;
    }

    public static string Build(AppHost host)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# TouchFlow hardware compatibility report").AppendLine();
        sb.AppendLine($"Generated {DateTime.Now:yyyy-MM-dd HH:mm} by TouchFlow {typeof(AppHost).Assembly.GetName().Version?.ToString(3)}.").AppendLine();
        const string bios = @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS";
        sb.AppendLine($"- Computer: {Registry.GetValue(bios, "SystemManufacturer", "?")} {Registry.GetValue(bios, "SystemProductName", "?")}");
        sb.AppendLine($"- Windows: {Environment.OSVersion.Version}").AppendLine();
        sb.AppendLine("## Capabilities").AppendLine().AppendLine("| Area | Result | Detail |").AppendLine("|---|---|---|");
        foreach (var c in Capabilities(host)) sb.AppendLine($"| {c.Name} | {c.LevelText} | {c.Detail} |");
        foreach (var p in TouchpadEngine.Detect())
            sb.AppendLine().AppendLine($"Trackpad VID {p.VendorId:X4}, PID {p.ProductId:X4}, resolution {p.LogicalWidth} × {p.LogicalHeight}.");
        var checks = host.Store.LoadChecks();
        sb.AppendLine().AppendLine("## Gestures performed on this trackpad").AppendLine().AppendLine("| Zone | Gesture | Recognized |").AppendLine("|---|---|---|");
        var bindings = DefaultProfiles.StandardBindings();
        foreach (var z in Enum.GetValues<Zone>())
            foreach (var k in Labels.KindsFor(z).Where(k => bindings.ContainsKey(AppProfile.Key(z, k))))
            {
                var c = checks.FirstOrDefault(x => x.Zone == z && x.Kind == k);
                sb.AppendLine($"| {z} | {Labels.Of(k)} | {(c is null ? "Not tried yet" : $"Yes, {c.When:yyyy-MM-dd HH:mm}")} |");
            }
        return sb.ToString();
    }
}
