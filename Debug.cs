// ============================================================================
// Debug.cs
// ----------------------------------------------------------------------------
// Global debug flag + wrapper. When Dbg.DebugEnabled is false (default),
// Info/Warn are silenced. Errors always Logger.
//
// Toggle at runtime using the F10 key
//     Dbg.DebugEnabled = true;
// ============================================================================

namespace Catapult
{
    public static class Dbg
    {
        public static bool DebugEnabled = false;

        public static void LogInfo(string msg)
        {
            if (DebugEnabled)
                Plugin.Logger.LogInfo(msg);
        }

        public static void Warn(string msg)
        {
            if (DebugEnabled)
                Plugin.Logger.LogWarning(msg);
        }

        public static void Error(string msg)
        {
            Plugin.Logger.LogError(msg); // errors always Logger
        }
    }
}
