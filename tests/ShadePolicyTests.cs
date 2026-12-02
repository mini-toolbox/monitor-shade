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
            var keepLit = new HashSet<string>(Connected.Where(id => !Settings.CanShade(id)), StringComparer.OrdinalIgnoreCase);
            var covered = policy.Update(Connected, active, keepLit, Settings.AllOn, now, Settings.DelayMs);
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

    private static void PinAndUnpin()
    {
        var d = new Desktop();
        d.Settings.Mode = ShadeMode.Reference;
        d.Expect(0, "A");
        d.Expect(1000, "A", "B", "C");
        d.Settings.Pins.Add("B");
        d.Expect(1001, "A", "C");
        d.Expect(2001, "A", "C");
        d.Settings.Pins.Remove("B");
        d.Expect(2002, "A", "C");
        d.Expect(3002, "A", "B", "C");
    }

    private static void PauseAndRecoverPointer()
    {
        var d = new Desktop();
        d.Expect(0, "A");
        d.Expect(1000, "A", "B", "C");
        d.Settings.AllOn = true;
        d.Expect(1001, "A");
        d.Settings.AllOn = false;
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

    private static void SwitchModesAndRestore()
    {
        var d = new Desktop();
        d.Settings.DelayMs = 0;
        d.Settings.Pins.Add("B");
        d.Settings.SingleId = "c";
        d.Expect(0, "A", "B", "C");
        d.Settings.Mode = ShadeMode.Single;
        d.Expect(1, "A", "C");
        d.Expect(2, "C");
        d.Settings.Mode = ShadeMode.Reference;
        d.Expect(3, "C", "A");
        d.Settings.AllOn = true;
        d.Expect(4, "C");
        d.Settings.AllOn = false;
        d.Expect(5, "C", "A");
        d.Settings.Mode = ShadeMode.Single;
        d.Expect(6, "B", "C");
        d.Settings.Mode = ShadeMode.Focus;
        d.Expect(7, "B", "A", "C");
    }

    private static void SingleTargetDisconnected()
    {
        var d = new Desktop();
        d.Settings.DelayMs = 0;
        d.Settings.Mode = ShadeMode.Single;
        d.Expect(0, "A");                    // No selection leaves all displays on.
        d.Settings.SingleId = "C";
        d.Expect(1, "B", "C");
        d.Connected = new[] { "A", "B" };
        d.Expect(2, "A");
        d.Connected = new[] { "A", "B", "D" };
        d.Expect(3, "A");                    // Another display cannot inherit C's role.
        d.Connected = new[] { "A", "B", "D", "C" };
        d.Expect(4, "D", "C");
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

    private static void MigrateLegacySettings()
    {
        WithSettingsFile(delegate(string file)
        {
            var settings = new Preferences(file);
            settings.Load();
            if (settings.Mode != ShadeMode.Focus || settings.AllOn || settings.DelayMs != 0)
                throw new Exception("New installations must use immediate focus mode");

            File.WriteAllLines(file, new[] { "delayMs=5000", "pin=B", "pin=C" });
            settings.Load();
            if (settings.Mode != ShadeMode.Reference || !settings.CanShade("A")
                || settings.CanShade("b") || settings.CanShade("C") || settings.DelayMs != 5000)
                throw new Exception("Legacy pins or delay lost during migration");
            settings.Save();
            var migrated = new Preferences(file);
            migrated.Load();
            if (migrated.Mode != ShadeMode.Reference || !migrated.Pins.SetEquals(new[] { "B", "C" }))
                throw new Exception("Migrated reference mode did not survive restart");

            File.WriteAllText(file, "delayMs=1000");
            settings.Load();
            if (settings.Mode != ShadeMode.Focus || !settings.CanShade("B") || settings.DelayMs != 1000)
                throw new Exception("Legacy settings without pins must use focus mode");
        });
    }

    private static void PersistModeAndInactiveSelections()
    {
        WithSettingsFile(delegate(string file)
        {
            var saved = new Preferences(file) { DelayMs = 3000, AllOn = true, SingleId = "C" };
            saved.Pins.Add("A");
            saved.Pins.Add("B");
            foreach (ShadeMode mode in new[] { ShadeMode.Focus, ShadeMode.Single, ShadeMode.Reference })
            {
                saved.Mode = mode;
                saved.Save();
                var restored = new Preferences(file);
                restored.Load();
                if (restored.Mode != mode || !restored.AllOn || restored.DelayMs != 3000
                    || restored.SingleId != "C" || !restored.Pins.SetEquals(saved.Pins)
                    || restored.CanShade("C"))
                    throw new Exception("Round trip lost settings for " + mode);
            }
            saved.AllOn = false;
            saved.Save();
            var enabled = new Preferences(file);
            enabled.Load();
            if (enabled.AllOn || enabled.CanShade("A") || !enabled.CanShade("C"))
                throw new Exception("Restoring from all-on failed to persist");
        });
    }

    private static int Main()
    {
        var cases = new Action[] { CrossingScreens, PinAndUnpin, PauseAndRecoverPointer,
            DisconnectAndReconnect, ChangeDelay, WakeForEachDeadline, SwitchModesAndRestore,
            SingleTargetDisconnected, MigrateLegacySettings, PersistModeAndInactiveSelections };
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
