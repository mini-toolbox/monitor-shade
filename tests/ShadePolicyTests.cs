using System;
using System.Collections.Generic;
using System.Linq;
using MonitorShade;

internal static class ShadePolicyTests
{
    private sealed class Desktop
    {
        private readonly ShadePolicy policy = new ShadePolicy();
        public string[] Connected = { "A", "B", "C" };
        public readonly Preferences Settings = new Preferences() { DelayMs = 1000 };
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

    private static void NewSessionStartsWithDefaults()
    {
        var first = new Preferences { Scope = ShadeScope.Single, ScreenId = "C", DelayMs = 5000 };
        var second = new Preferences();
        if (second.Scope != ShadeScope.All || second.ScreenId != null || second.DelayMs != 0
            || !second.IsSelected("A") || !first.IsSelected("C"))
            throw new Exception("A new session did not start with immediate shading on all screens");
    }

    private static int Main()
    {
        var cases = new Action[] { CrossingScreens, SingleAndAllRespectDelay, PauseAndRecoverPointer,
            DisconnectAndReconnect, ChangeDelay, WakeForEachDeadline, SingleSurvivesReconnectAndAllIncludesNewScreens,
            NewSessionStartsWithDefaults };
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
