using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MonitorShade;

internal static class ShadePolicyTests
{
    private sealed class Desktop
    {
        private readonly ShadePolicy policy = new ShadePolicy();
        public string[] Connected = { "A", "B", "C" };
        public readonly Preferences Settings = new Preferences(null) { DelayMs = 1000 };
        public long NextChange { get { return policy.NextChangeMs; } }

        public void Expect(long now, string active, params string[] expected)
        {
            var selected = new HashSet<string>(Connected.Where(Settings.IsSelected), StringComparer.OrdinalIgnoreCase);
            var covered = policy.Update(Connected, active, selected, Settings.Paused, now, Settings.DelayMs);
            if (!covered.SetEquals(expected))
                throw new Exception(string.Format("At {0} ms with pointer on {1}: expected [{2}], got [{3}]",
                    now, active ?? "(unknown)", string.Join(", ", expected), string.Join(", ", covered)));
        }
    }

    private static void WakeForEachDeadline()
    {
        var d = new Desktop();
        d.Expect(0, "A");
        d.Expect(700, "B");
        if (d.NextChange != 1000) throw new Exception("Lost the original deadline for C");
        d.Expect(d.NextChange, "B", "C");
        if (d.NextChange != 1700) throw new Exception("Lost the later deadline for A");
        d.Expect(d.NextChange, "B", "A", "C");
        if (d.NextChange != long.MaxValue) throw new Exception("Idle desktop is still scheduling updates");
    }

    private static void CrossingScreens()
    {
        var d = new Desktop();
        d.Expect(0, "A");
        d.Expect(800, "B");                  // A's countdown begins when the pointer leaves.
        d.Expect(1000, "B", "C");            // C's earlier countdown continues.
        d.Expect(1799, "B", "C");
        d.Expect(1800, "B", "A", "C");
        d.Expect(1801, "c", "A");            // Entering a black screen reveals it immediately.
        d.Expect(1900, "B", "A");            // Returning to B cancels its pending blackout.
        d.Expect(2900, "B", "A", "C");
    }

    private static void DeselectAndReselect()
    {
        var d = new Desktop();
        d.Expect(0, "A");
        d.Expect(1000, "A", "B", "C");
        d.Settings.ToggleScreen("B", d.Connected);
        d.Expect(1001, "A", "C");
        d.Expect(2001, "A", "C");
        d.Settings.ToggleScreen("B", d.Connected);
        d.Expect(2002, "A", "C");
        d.Expect(3002, "A", "B", "C");
    }

    private static void PauseAndRecoverPointer()
    {
        var d = new Desktop();
        d.Expect(0, "A");
        d.Expect(1000, "A", "B", "C");
        d.Settings.Paused = true;
        d.Expect(1001, "A");
        d.Settings.Paused = false;
        d.Expect(5000, "B");
        d.Expect(6000, "B", "A", "C");
        d.Expect(6001, null);
        d.Expect(7000, "removed");
        d.Expect(8000, "C");
        d.Expect(8999, "C");
        d.Expect(9000, "C", "A", "B");
    }

    private static void DisconnectAndReconnect()
    {
        var d = new Desktop();
        d.Expect(0, "A");
        d.Expect(1000, "A", "B", "C");
        d.Connected = new[] { "A", "B" };
        d.Expect(1100, "A", "B");
        d.Connected = new[] { "A", "B", "C" };
        d.Expect(1300, "A", "B");
        d.Expect(2300, "A", "B", "C");
        d.Connected = new[] { "B" };
        d.Expect(2301, "B");
        d.Connected = new[] { "B", "C" };
        d.Expect(4000, "B");
        d.Expect(5000, "B", "C");
    }

    private static void ChangeDelay()
    {
        var d = new Desktop();
        d.Expect(0, "A");
        d.Settings.DelayMs = 0;
        d.Expect(100, "A", "B", "C");
        d.Expect(101, "B", "A", "C");
        d.Settings.DelayMs = 500;
        d.Expect(500, "B", "C");
        d.Expect(601, "B", "A", "C");
    }

    private static void SelectedScreensSurviveReconnect()
    {
        var d = new Desktop();
        d.Settings.DelayMs = 0;
        d.Settings.ToggleScreen("A", d.Connected);
        d.Settings.ToggleScreen("B", d.Connected);
        d.Expect(1, "B", "C");
        d.Connected = new[] { "A", "B" };
        d.Expect(2, "A");
        d.Connected = new[] { "A", "B", "D" };
        d.Expect(3, "A");                    // A newly connected monitor starts unchecked.
        d.Settings.ToggleScreen("b", d.Connected);
        d.Connected = new[] { "A", "B", "D", "C" };
        d.Expect(4, "D", "B", "C");          // C remained selected while it was unplugged.
        d.Settings.Paused = true;
        d.Expect(5, "D");
        d.Settings.Paused = false;
        d.Expect(6, "C", "B");
    }

    private static void WithSettingsFile(Action<string> test)
    {
        string directory = Path.Combine(Path.GetTempPath(), "MonitorShadeTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "settings.txt");
        try { test(file); }
        finally
        {
            File.Delete(file);
            File.Delete(file + ".tmp");
            Directory.Delete(directory);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void MigrateLegacySingle()
    {
        WithSettingsFile(delegate(string file)
        {
            const string first = @"\\.\DISPLAY1", second = @"\\.\DISPLAY2", third = @"\\.\DISPLAY3";
            File.WriteAllLines(file, new[] { "delayMs=5000", "mode=Single", "allOn=true",
                "singleId=" + third, "pin=" + first, "pin=" + second });
            var settings = new Preferences(file);
            settings.Load();
            Check(settings.Paused && settings.DelayMs == 5000, "Legacy pause or delay lost");
            Check(!settings.IsSelected(first) && !settings.IsSelected(second)
                && settings.IsSelected(third) && !settings.IsSelected("new"), "Single selected the wrong screens");
            settings.ToggleScreen(first, new[] { first, second }); // Third display is unplugged during the edit.
            settings.Save();
            var restored = new Preferences(file);
            restored.Load();
            Check(restored.IsSelected(first) && !restored.IsSelected(second) && restored.IsSelected(third)
                && !restored.IsSelected("new") && restored.Paused, "Lost paused checklist or disconnected target");
            string[] oldKeys = { "mode", "allOn", "singleId", "pin" };
            Check(!File.ReadAllLines(file).Any(line => oldKeys.Contains(line.Split('=')[0])),
                "Old mode keys found in a newly saved settings file");
        });
    }

    private static void MigrateLegacyFocusAndReference()
    {
        WithSettingsFile(delegate(string file)
        {
            var settings = new Preferences(file);
            settings.Load();
            Check(settings.IsSelected("A") && settings.IsSelected("new") && !settings.Paused
                && settings.DelayMs == 0, "New installs must use immediate shading on all screens");
            File.WriteAllLines(file, new[] { "mode=Focus", "singleId=C", "pin=B" });
            settings.Load();
            Check(new[] { "A", "B", "C", "new" }.All(settings.IsSelected), "Focus inherited dormant selections");

            foreach (string mode in new[] { "Reference", "2", "unknown", "99", "", null })
            {
                var legacy = new List<string> { "pin=B", "singleId=A" };
                if (mode != null) legacy.Add("mode=" + mode);
                File.WriteAllLines(file, legacy);
                settings.Load();
                settings.Save();
                settings.Load();
                Check(settings.IsSelected("A") && !settings.IsSelected("b")
                    && settings.IsSelected("C") && settings.IsSelected("new"), "Legacy exclusions lost");
                settings.ToggleScreen("C", new[] { "A", "B", "C" });
                Check(settings.IsSelected("A") && !settings.IsSelected("B") && !settings.IsSelected("C")
                    && !settings.IsSelected("new"), "Edited reference checklist included a new screen");
            }
            File.WriteAllLines(file, new[] { "mode=1", "mode=bad", "singleId=A", "pin=B" });
            settings.Load();
            Check(settings.IsSelected("A") && !settings.IsSelected("C") && !settings.IsSelected("new"),
                "Numeric single mode or the last valid mode was not preserved");
            File.WriteAllLines(file, new[] { "mode=0", "pin=C" });
            settings.Load();
            Check(settings.IsSelected("C"), "Numeric focus mode inherited stale pins");
        });
    }

    private static void PersistEmptySelectionAndPause()
    {
        WithSettingsFile(delegate(string file)
        {
            var saved = new Preferences(file) { DelayMs = 3000, Paused = true };
            string[] connected = { "A", "B", "C" };
            foreach (string id in connected) saved.ToggleScreen(id, connected);
            saved.Save();
            var restored = new Preferences(file);
            restored.Load();
            Check(restored.Paused && restored.DelayMs == 3000 && !connected.Any(restored.IsSelected)
                && !restored.IsSelected("D"), "Empty checklist did not survive restart");
            restored.ToggleScreen("a", connected);
            Check(restored.IsSelected("A") && restored.Paused, "Paused state obscured the user's selection");
            restored.Paused = false;
            restored.Save();
            restored.Load();
            Check(!restored.Paused && restored.IsSelected("A") && !restored.IsSelected("B")
                && !restored.IsSelected("C") && !restored.IsSelected("D"), "Resuming changed the checklist");
        });
    }

    private static int Main()
    {
        var cases = new Action[] { CrossingScreens, DeselectAndReselect, PauseAndRecoverPointer,
            DisconnectAndReconnect, ChangeDelay, WakeForEachDeadline, SelectedScreensSurviveReconnect,
            MigrateLegacySingle, MigrateLegacyFocusAndReference, PersistEmptySelectionAndPause };
        foreach (Action test in cases)
        {
            try { test(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FAIL {0}: {1}", test.Method.Name, ex.Message);
                return 1;
            }
            Console.WriteLine("PASS {0}", test.Method.Name);
        }
        return 0;
    }
}
