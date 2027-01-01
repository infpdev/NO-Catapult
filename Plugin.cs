using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using Rewired;
using UnityEngine;

namespace Catapult;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
public class Plugin : BaseUnityPlugin
{
    internal static new ManualLogSource Logger;

    private Harmony harmony;

    private void Awake()
    {
        Logger = base.Logger;
        harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
        harmony.PatchAll();

        Logger.LogInfo($"Plugin {MyPluginInfo.PLUGIN_GUID} is loaded!");
    }

    private void Update()
    {
        if (
            ReInput.isReady
            && ReInput.controllers.Keyboard != null
            && ReInput.controllers.Keyboard.GetKeyDown(KeyCode.F10)
        )
        {
            Dbg.DebugEnabled = !Dbg.DebugEnabled;
            Logger.LogInfo("Debug logging: " + (Dbg.DebugEnabled ? "ON" : "OFF"));
        }
    }
}
