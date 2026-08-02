using Godot.Bridge;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace MoreBakaOptions.Scripts;

// Registers the mod entry point.
[ModInitializer(nameof(Init))]
public class Entry
{
    public const string ModId = "MoreBakaOptions";

    public static void Init()
    {
        var harmony = new Harmony("sts2.rlef.MoreBakaOptions");
        harmony.PatchAll();
        ScriptManagerBridge.LookupScriptsInAssembly(typeof(Entry).Assembly);
        ModConfigBridge.DeferredRegister();
        Log.Info($"{ModId} initialized!");
    }
}
