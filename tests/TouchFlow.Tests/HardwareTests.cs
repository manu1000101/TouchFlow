using System.Diagnostics;
using TouchFlow.AppSwitcher;
using TouchFlow.GestureEngine;
using TouchFlow.MediaControls;
using TouchFlow.SystemControls;
using Xunit.Abstractions;

namespace TouchFlow.Tests;

/// <summary>
/// Runs against the real machine and puts everything back afterwards. Not part of the default run:
/// dotnet test --filter Category=Hardware
/// </summary>
[Trait("Category", "Hardware")]
[Collection("Hardware")]
public class HardwareTests(ITestOutputHelper output)
{
    private readonly NullLog _log = new();

    [Fact]
    public void Precision_touchpad_is_detected()
    {
        var pads = TouchpadEngine.Detect();
        foreach (var p in pads) output.WriteLine($"HW: touchpad {p.VendorId:X4}:{p.ProductId:X4} fingers={p.MaxContactsPerReport} {p.Size.WidthMm:0.0}x{p.Size.HeightMm:0.0} mm known={p.SizeKnown}");
        Assert.NotEmpty(pads);
        Assert.True(pads[0].MaxContactsPerReport >= 1);
    }

    [Fact]
    public void Volume_and_mute_change_and_restore()
    {
        var v = new VolumeController();
        double before = v.Volume;
        var muted = v.Muted;
        output.WriteLine($"HW: audio device '{v.DeviceName}' volume={before:P0} muted={muted}");
        try
        {
            v.Muted = true; Assert.True(v.Muted);
            v.Volume = 0.30; Assert.Equal(0.30, v.Volume, 2);
            v.Volume = 0.42; Assert.Equal(0.42, v.Volume, 2);
            v.Muted = false; Assert.False(v.Muted);
        }
        finally { v.Volume = before; v.Muted = muted; }
        Assert.Equal(before, v.Volume, 2);

        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 50; i++) v.Volume = before;
        output.WriteLine($"HW: volume set takes {sw.Elapsed.TotalMilliseconds / 50:0.0} ms");
    }

    [Fact]
    public void Brightness_changes_and_restores()
    {
        var b = new BrightnessController(_log, () => true);
        foreach (var m in b.GetMonitors()) output.WriteLine($"HW: monitor '{m.Name}' internal={m.IsInternal} supported={m.Supported} {m.Percent}%");
        var internalOnly = new BrightnessController(_log, () => false);
        var before = internalOnly.Get();
        Assert.NotNull(before);
        try
        {
            foreach (var target in new[] { 60, 80 })
            {
                var sw = Stopwatch.StartNew();
                Assert.True(internalOnly.Set(target));
                output.WriteLine($"HW: brightness set takes {sw.ElapsedMilliseconds} ms");
                Assert.Equal(target, internalOnly.Get());
                Settle(internalOnly, target);
            }
        }
        finally { internalOnly.Set(before.Value); }
        Settle(internalOnly, before.Value);

        Assert.Empty(_log.Problems);
    }

    private static void Settle(BrightnessController b, int target) =>
        Assert.True(SpinWait.SpinUntil(() => { Thread.Sleep(50); return Math.Abs(b.ReadHardware()!.Value - target) <= 2; }, 3000), $"panel never reached {target}%");

    [Fact]
    public void Running_windows_are_listed()
    {
        var windows = new WindowSwitcher(_log).GetWindows();
        output.WriteLine("HW: windows from " + string.Join(", ", windows.Select(w => w.AppName).Distinct()));
        Assert.NotEmpty(windows);
        Assert.All(windows, w => Assert.False(string.IsNullOrWhiteSpace(w.Title)));
    }

    [Fact]
    public async Task Media_sessions_can_be_queried()
    {
        var s = await new MediaController(new WindowsShell(_log), () => null, _log).GetSnapshotAsync();
        output.WriteLine(s is null ? "HW: no media session" : $"HW: session {s.App} playing={s.IsPlaying} canSeek={s.CanSeek} {s.Position:g}/{s.Duration:g}");
        Assert.Empty(_log.Problems);
    }

    [Fact]
    public void Switching_really_changes_the_foreground_window()
    {
        var switcher = new WindowSwitcher(_log);
        var original = GetForegroundWindow();
        var helpers = new[] { "A", "B" }.Select(n => Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -WindowStyle Hidden -Command \"Add-Type -AssemblyName System.Windows.Forms; $f=New-Object Windows.Forms.Form; $f.Text='TouchFlow test {n}'; $f.Width=360; $f.Height=160; [void]$f.ShowDialog()\"") { CreateNoWindow = true })!).ToArray();
        try
        {
            AppWindow? a = null, b = null;
            Assert.True(SpinWait.SpinUntil(() =>
            {
                Thread.Sleep(200);
                var all = switcher.GetWindows();
                a = all.FirstOrDefault(w => w.Title == "TouchFlow test A");
                b = all.FirstOrDefault(w => w.Title == "TouchFlow test B");
                return a != null && b != null;
            }, 15000), "helper windows never appeared");
            foreach (var target in new[] { a!, b!, a!, b! })
            {
                Assert.True(switcher.Activate(target));
                Assert.Equal(target.Handle, GetForegroundWindow());
            }
            var next = switcher.Cycle(1);
            Assert.NotNull(next);
            Assert.NotEqual(b!.Handle, next.Handle);
            Assert.Equal(next.Handle, GetForegroundWindow());
        }
        finally
        {
            foreach (var h in helpers) { h.Kill(); h.Dispose(); }
            if (original != 0) switcher.Activate(new(original, 0, "", "", "", null));
        }
    }

    /// <summary>Plays a silent clip in a separate, temporary Edge profile and controls it through Windows.</summary>
    [Fact]
    public async Task Browser_media_can_be_paused_and_seeked()
    {
        var edge = new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
            .Select(f => Path.Combine(Environment.GetFolderPath(f), @"Microsoft\Edge\Application\msedge.exe")).FirstOrDefault(File.Exists);
        Assert.NotNull(edge);
        var dir = Directory.CreateTempSubdirectory("touchflow-media").FullName;
        const int rate = 8000, seconds = 300;
        using (var w = new BinaryWriter(File.Create(Path.Combine(dir, "silence.wav"))))
        {
            w.Write("RIFF"u8); w.Write(36 + rate * seconds * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(rate * seconds * 2);
            w.Write(new byte[rate * seconds * 2]);
        }
        File.WriteAllText(Path.Combine(dir, "t.html"), "<title>TouchFlow media test</title><audio src='silence.wav' autoplay controls></audio>");
        var process = Process.Start(edge, $"--user-data-dir=\"{dir}\\profile\" --no-first-run --no-default-browser-check --autoplay-policy=no-user-gesture-required --window-size=420,240 --app=\"file:///{dir.Replace('\\', '/')}/t.html\"");
        try
        {
            var media = new MediaController(new WindowsShell(_log), () => "msedge", _log);
            MediaSnapshot? s = null;
            for (var i = 0; i < 80 && s is not { App: "Microsoft Edge", IsPlaying: true, Duration.TotalSeconds: > 0 }; i++) { await Task.Delay(250); s = await media.GetSnapshotAsync(); }
            output.WriteLine($"HW: Edge session playing={s?.IsPlaying} canSeek={s?.CanSeek} {s?.Position:g}/{s?.Duration:g}");
            Assert.Equal("Microsoft Edge", s!.App);
            Assert.True(s.CanSeek);

            async Task<double> Settled() { await Task.Delay(2500); return (await media.GetSnapshotAsync())!.Position.TotalSeconds; }
            Assert.True((await media.PlayPauseAsync()).Ok);
            var paused = await Settled();
            Assert.False((await media.GetSnapshotAsync())!.IsPlaying);
            foreach (var (offset, expected) in new[] { (30, 30), (10, 40), (-10, 30), (-300, -paused) })
            {
                var r = await media.SeekByAsync(TimeSpan.FromSeconds(offset));
                Assert.True(r.Ok, r.Message);
                var now = await Settled();
                output.WriteLine($"HW: seek {offset:+0;-0} s -> {now:0.0} s (started at {paused:0.0})");
                Assert.InRange(now, Math.Max(0, paused + expected - 1.5), paused + expected + 1.5);
            }
            Assert.True((await media.PlayPauseAsync()).Ok);
            await Task.Delay(1500);
            Assert.True((await media.GetSnapshotAsync())!.IsPlaying);
        }
        finally
        {
            // Only the Edge processes started for this temporary profile.
            process!.Kill(entireProcessTree: true);
            process.WaitForExit(5000);
            await Task.Delay(1000);
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetForegroundWindow();
}