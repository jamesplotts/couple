using HarmonyLib;
using Railroader.Modding;

namespace Couple
{
    // Entry point for Railroader's built-in mod loader (0.6+).
    public sealed class ModEntry : IModEntryPoint
    {
        internal static IModLogger Log;
        private const string HarmonyId = "jamesplotts.couple";
        private Harmony _harmony;

        public void OnModLoad(IModContext context)
        {
            Log = context.Log;
            _harmony = new Harmony(HarmonyId);
            _harmony.PatchAll(typeof(ModEntry).Assembly);
        }

        public void OnModUnload()
        {
            Watcher.Stop();
            _harmony?.UnpatchAll(HarmonyId);
            _harmony = null;
            Log = null;
        }
    }
}
