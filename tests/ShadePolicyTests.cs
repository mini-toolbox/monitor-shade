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
            var covered = policy.Update(Connected, active, selected, Settings.Scope == ShadeScope.AlwaysOn, now, Settings.DelayMs);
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

    private static void SingleAndAllRespectDelay()
    {
        var d = new Desktop();
        d.Expect(0, "A");
        d.Expect(1000, "A", "B", "C");
        d.Settings.Scope = ShadeScope.Single;
        d.Settings.ScreenId = "C";
        d.Expect(1001, "A", "C");
        d.Expect(2001, "A", "C");
        d.Settings.Scope = ShadeScope.All;
        d.Expect(2002, "A", "C");
        d.Expect(3002, "A", "B", "C");
    }

    private static void PauseAndRecoverPointer()
    {
        var d = new Desktop();
        d.Expect(0, "A");
        d.Expect(1000, "A", "B", "C");
        d.Settings.Scope = ShadeScope.AlwaysOn;
        d.Expect(1001, "A");
        d.Settings.Scope = ShadeScope.All;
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

    private static void SingleSurvivesReconnectAndAllIncludesNewScreens()
    {
        var d = new Desktop();
        d.Settings.DelayMs = 0;
        d.Settings.Scope = ShadeScope.Single;
        d.Settings.ScreenId = "c";
        d.Expect(1, "B", "C");
        d.Connected = new[] { "A", "B" };
        d.Expect(2, "A");
        d.Connected = new[] { "A", "B", "D" };
        d.Expect(3, "A");                    // New display D is outside the single-screen scope.
        d.Connected = new[] { "A", "B", "D", "C" };
        d.Expect(4, "D", "C");               // The original C is shaded when it returns.
        d.Settings.Scope = ShadeScope.AlwaysOn;
        d.Expect(5, "D");
        d.Settings.Scope = ShadeScope.All;
        d.Expect(6, "C", "A", "B", "D");
        d.Connected = new[] { "A", "B", "C", "D", "E" };
        d.Expect(7, "E", "A", "B", "C", "D");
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

    private static readonly string[] Three = { @"\\.\DISPLAY1", @"\\.\DISPLAY2", @"\\.\DISPLAY3" };

    private static void MigrateChecklist()
    {
        WithSettingsFile(delegate(string file)
        {
            string first = Three[0], second = Three[1], third = Three[2];
            File.WriteAllLines(file, new[] { "delayMs=5000", "paused=false", "defaultSelected=false", "selected=" + third });
            var settings = new Preferences(file);
            settings.Load(new[] { first, second });
            Check(settings.Scope == ShadeScope.Single && settings.ScreenId == third && settings.IsSelected(third)
                && !settings.IsSelected(first) && settings.DelayMs == 5000, "Unplugged display 3 or delay lost");

            File.WriteAllLines(file, new[] { "defaultSelected=false", "selected=" + first, "selected=" + second });
            settings.Load(Three);
            Check(settings.Scope == ShadeScope.AlwaysOn, "A partial multi-selection started shading extra screens");
            File.AppendAllLines(file, new[] { "selected=" + third });
            settings.Load(Three);
            Check(settings.Scope == ShadeScope.All && settings.IsSelected("new"), "Complete checklist did not migrate to All");
            File.AppendAllLines(file, new[] { "paused=true" });
            settings.Load(Three);
            Check(settings.Scope == ShadeScope.AlwaysOn, "Pause did not take precedence over selected IDs");

            File.WriteAllText(file, "defaultSelected=false");
            settings.Load(Three);
            Check(settings.Scope == ShadeScope.AlwaysOn, "Empty checklist started shading screens");
            File.WriteAllText(file, "defaultSelected=true");
            settings.Load(new string[0]);
            Check(settings.Scope == ShadeScope.All && settings.IsSelected("new"), "Unconditional All depended on connected screens");
            File.WriteAllLines(file, new[] { "defaultSelected=true", "excluded=" + first, "excluded=" + second });
            settings.Load(Three);
            Check(settings.Scope == ShadeScope.Single && settings.ScreenId == third, "Exclusions failed to migrate to single");
        });
    }

    private static void MigrateLegacyModes()
    {
        WithSettingsFile(delegate(string file)
        {
            var settings = new Preferences(file);
            settings.Load(Three);
            Check(settings.Scope == ShadeScope.All && settings.IsSelected("new")
                && settings.DelayMs == 0, "New installs must use immediate shading on all screens");
            foreach (string mode in new[] { "Focus", "0" })
            {
                File.WriteAllLines(file, new[] { "mode=" + mode, "singleId=" + Three[2], "pin=" + Three[1] });
                settings.Load(new string[0]);
                Check(settings.Scope == ShadeScope.All, "Focus inherited inactive pins");
            }
            foreach (string mode in new[] { "Single", "1" })
            {
                File.WriteAllLines(file, new[] { "mode=" + mode, "mode=bad", "delayMs=3000", "singleId=" + Three[2],
                    "pin=" + Three[0], "pin=" + Three[1] });
                settings.Load(new string[0]);
                Check(settings.Scope == ShadeScope.Single && settings.ScreenId == Three[2] && settings.DelayMs == 3000,
                    "Legacy single-screen target or delay lost");
            }
            foreach (string mode in new[] { "Reference", "2", "unknown", "99", "", null })
            {
                var legacy = new List<string> { "pin=" + Three[0], "pin=" + Three[1], "singleId=" + Three[0] };
                if (mode != null) legacy.Add("mode=" + mode);
                File.WriteAllLines(file, legacy);
                settings.Load(Three);
                Check(settings.Scope == ShadeScope.Single && settings.ScreenId == Three[2], "Legacy exclusions lost");
            }
            File.WriteAllLines(file, new[] { "mode=Reference", "pin=" + Three[2] });
            settings.Load(Three);
            Check(settings.Scope == ShadeScope.AlwaysOn, "Reference with two eligible screens widened to All");
            settings.Load(new[] { Three[0], Three[1] });
            Check(settings.Scope == ShadeScope.AlwaysOn, "Disconnected always-on screen would be shaded on reconnect");
            File.WriteAllLines(file, new[] { "mode=Single", "singleId=" + Three[2], "allOn=true" });
            settings.Load(Three);
            Check(settings.Scope == ShadeScope.AlwaysOn, "Legacy all-on did not win over mode");
        });
    }

    private static void PersistOnlyActiveScope()
    {
        WithSettingsFile(delegate(string file)
        {
            var saved = new Preferences(file) { DelayMs = 3000, ScreenId = Three[2] };
            foreach (ShadeScope scope in new[] { ShadeScope.Single, ShadeScope.All, ShadeScope.AlwaysOn })
            {
                saved.Scope = scope;
                saved.Save();
                var expected = new HashSet<string> { "scope=" + scope, "delayMs=3000" };
                if (scope == ShadeScope.Single) expected.Add("screenId=" + Three[2]);
                Check(expected.SetEquals(File.ReadAllLines(file)), "Saved inactive or obsolete fields");
                var restored = new Preferences(file);
                restored.Load(new string[0]);
                Check(restored.Scope == scope && restored.DelayMs == 3000, "Scope or delay changed on restart");
                Check(restored.ScreenId == (scope == ShadeScope.Single ? Three[2] : null), "Wrong restored target ID");
            }
        });
    }

    private static int Main()
    {
        var cases = new Action[] { CrossingScreens, SingleAndAllRespectDelay, PauseAndRecoverPointer,
            DisconnectAndReconnect, ChangeDelay, WakeForEachDeadline, SingleSurvivesReconnectAndAllIncludesNewScreens,
            MigrateChecklist, MigrateLegacyModes, PersistOnlyActiveScope };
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
