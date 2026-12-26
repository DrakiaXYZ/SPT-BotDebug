using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using DrakiaXYZ.BotDebug.Components;
using DrakiaXYZ.BotDebug.Helpers;
using DrakiaXYZ.BotDebug.VersionChecker;
using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace DrakiaXYZ.BotDebug
{
    [BepInPlugin("xyz.drakia.botdebug", "DrakiaXYZ-BotDebug", "2.0.0")]
#if !STANDALONE
#if !DEBUG
    [BepInDependency("com.sptushonka.core", "~5.0.0")]
#endif
    [BepInDependency("xyz.drakia.bigbrain", "^2.0.0")]
#endif
    public class BotDebugPlugin : BasePlugin
    {
        internal static ManualLogSource LogSource { get; private set; }

        public override void Load()
        {
            LogSource = Log;

#if !STANDALONE
            if (!TarkovVersion.CheckEftVersion(Log, MetadataHelper.GetMetadata(this), Config))
            {
                // Don't throw here, BepInEx 6 drops a plugin that throws in Load and the config menu error would never be shown
                return;
            }
#endif

            Settings.Init(Config);

            new NewGamePatch().Enable();
        }
    }

    // Add the debug component every time a match starts
    internal class NewGamePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(GameWorld), nameof(GameWorld.OnGameStarted));

        [PatchPrefix]
        public static void PatchPrefix()
        {
            BotDebugComponent.Enable();
        }
    }
}
