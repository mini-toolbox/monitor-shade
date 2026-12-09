using System;

namespace MonitorShade
{
    internal enum ShadeScope { Single, All, AlwaysOn }

    internal sealed class Preferences
    {
        public ShadeScope Scope = ShadeScope.All;
        public string ScreenId;
        public int DelayMs;

        public bool IsSelected(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            return Scope == ShadeScope.All || (Scope == ShadeScope.Single
                && string.Equals(id, ScreenId, StringComparison.OrdinalIgnoreCase));
        }
    }
}
