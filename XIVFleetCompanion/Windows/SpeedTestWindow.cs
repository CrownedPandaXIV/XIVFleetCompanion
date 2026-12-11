using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace XIVFleetCompanion.Windows;

/// <summary>
/// 2.0 stage 1 (/xivfleet speedtest): times reading what the in-game windows will need from the database
/// (SpeedTest.cs), on a background thread, and watches the game's frames meanwhile to show it causes no stutter.
/// Only reads; nothing is written.
/// </summary>
public class SpeedTestWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private volatile bool running;
    private string? text;
    private string status = "";

    // The game's frame times (seconds), while this window is open: the longest over the last few seconds before
    // a test, and the longest while it runs.
    private readonly Queue<(DateTime At, float Seconds)> recentFrames = new();
    private static readonly TimeSpan FrameWindow = TimeSpan.FromSeconds(3);
    private float longestWhileRunning;
    // Frames are only seen while this page is drawn: with none seen during the test, no frame time is reported (rather
    // than 0 ms, which would read as no stutter).
    private int framesWhileRunning;
    private float? longestBefore;

    public SpeedTestWindow(Plugin plugin) : base($"XIV Fleet Companion: Speed test v{Plugin.VersionText}###XIVFleetCompanionSpeedTest")
    {
        Size = new Vector2(560, 400);
        SizeCondition = ImGuiCond.FirstUseEver;
        this.plugin = plugin;
    }

    public void Dispose() { }

    public void OpenAndRun()
    {
        IsOpen = true;
        Run();
    }

    public void Run()
    {
        if (running) return;
        if (plugin.OnThisPc)
        {
            status = "The speed test times a database on another PC. Your fleet file is on this PC, so there's nothing to time.";
            return;
        }
        var remote = plugin.Configuration.UseRemoteConnection;
        var (connectionString, error) = PostgresWriter.BuildConnectionString(remote);
        if (connectionString == null)
        {
            status = error ?? "The database isn't set up yet (Settings → Database).";
            return;
        }
        var where = $"v{Plugin.VersionText}, shared database";
        // The longest frame seen recently, before the test starts (null when the window has only just opened).
        longestBefore = recentFrames.Count > 0 ? recentFrames.Max(f => f.Seconds) * 1000f : null;
        longestWhileRunning = 0;
        framesWhileRunning = 0;
        running = true;
        status = "Reading what each page shows...";
        Task.Run(async () =>
        {
            try
            {
                var results = await SpeedTest.RunAsync(connectionString);
                text = SpeedTest.ToText(results, where, framesWhileRunning > 0 ? longestWhileRunning * 1000.0 : null, longestBefore);
                var failed = results.Count(r => r.Error != null);
                status = failed == 0 ? "" : $"{failed} part{(failed == 1 ? "" : "s")} failed (see below).";
            }
            catch (Exception ex)
            {
                text = null;
                status = $"The speed check couldn't run: {ex.Message}";
                Plugin.Log.Warning($"Fleet Companion: speed test failed — {ex}");
            }
            finally
            {
                running = false;
            }
        });
    }

    private void NoteFrame()
    {
        var now = DateTime.UtcNow;
        var seconds = ImGui.GetIO().DeltaTime;
        recentFrames.Enqueue((now, seconds));
        while (recentFrames.Count > 0 && now - recentFrames.Peek().At > FrameWindow)
            recentFrames.Dequeue();
        if (running) framesWhileRunning++;
        if (running && seconds > longestWhileRunning)
            longestWhileRunning = seconds;
    }

    // 2.x: drawn in Settings → Database → Speed Check; also still a window of its own.
    public override void Draw() => DrawSection();

    public void DrawPage() => DrawSection();

    private bool copied;

    // As the app's Speed Check: what it does, Run speed check (Checking... while it runs), Copy results, then the results.
    public void DrawSection()
    {
        NoteFrame();
        Ui.Wrapped("If pages are slow to load, this finds out why: how long reading what each page shows (Summary, Subs, Supplies " +
                   "and the rest) from the database takes, and whether the game stutters meanwhile (keep Settings open while it runs " +
                   "to see the longest game frame). It only reads, and takes up to a minute.");
        using (ImRaii.Disabled(running))
        {
            if (ImGui.Button(running ? "Checking..." : "Run speed check")) { copied = false; Run(); }
        }
        if (text != null && !running)
        {
            ImGui.SameLine();
            if (ImGui.Button(copied ? "Copied" : "Copy results"))
            {
                ImGui.SetClipboardText(text);
                copied = true;
            }
        }
        if (status.Length > 0)
        {
            ImGui.SameLine();
            Ui.Text(status);
        }
        if (text == null || running) return;
        foreach (var line in text.Split('\n'))
            Ui.Wrapped(line.TrimEnd('\r'));
    }
}
