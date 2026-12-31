using System;
using System.Collections.Generic;
using System.Linq;

namespace MonitorShade
{
    internal sealed class ShadePolicy
    {
        private static readonly StringComparer DisplayIds = StringComparer.OrdinalIgnoreCase;
        private readonly Dictionary<string, long> inactiveSince = new Dictionary<string, long>(DisplayIds);
        public long NextChangeMs { get; private set; }

        // nowMs is the caller's monotonic clock. Return the complete set to cover this tick.
        public HashSet<string> Update(IEnumerable<string> connectedIds, string activeId,
            ISet<string> selected, bool paused, long nowMs, int delayMs, bool idleShade)
        {
            NextChangeMs = long.MaxValue;
            var connected = new HashSet<string>(connectedIds, DisplayIds);
            if (idleShade) return connected;

            var covered = new HashSet<string>(DisplayIds);
            if (paused || connected.Count < 2 || !connected.Contains(activeId) || string.IsNullOrEmpty(activeId))
            {
                inactiveSince.Clear();
                return covered;
            }

            foreach (string removed in inactiveSince.Keys.Except(connected, DisplayIds).ToArray())
                inactiveSince.Remove(removed);

            foreach (string id in connected)
            {
                if (DisplayIds.Equals(id, activeId) || !selected.Contains(id))
                {
                    inactiveSince.Remove(id);
                    continue;
                }

                long since;
                if (!inactiveSince.TryGetValue(id, out since))
                {
                    since = nowMs;
                    inactiveSince.Add(id, since);
                }

                if (nowMs - since >= delayMs)
                    covered.Add(id);
                else
                    NextChangeMs = Math.Min(NextChangeMs, since + delayMs);
            }
            return covered;
        }
    }
}
