using Comfort.Common;
using DrakiaXYZ.BotDebug.Helpers;
using EFT;
using EFT.CameraControl;
using Il2CppInterop.Runtime.Attributes;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DrakiaXYZ.BotDebug.Components
{
    internal class BotDebugComponent : MonoBehaviour
    {
        private GameWorld gameWorld;
        private BotSpawner botSpawner;
        private Player localPlayer;

        private GUIStyle guiStyle;
        private float nextUpdateTime;
        private bool updateGuiPending = false;

        private Dictionary<string, BotData> botMap = new Dictionary<string, BotData>();
        private List<string> deadList = new List<string>();

#if DEBUG
        long memAllocUpdate = 0;
        long memAllocGui = 0;
        float lastMemOutUpdate = 0;
        float lastMemOutGui = 0;
        float memTimeframe = 5.0f;
#endif

        public BotDebugComponent(IntPtr pointer) : base(pointer)
        {
        }

        public void Awake()
        {
            botSpawner = (Singleton<IBotGame>.Instance).BotsController.BotSpawner;
            gameWorld = Singleton<GameWorld>.Instance;
            localPlayer = gameWorld.MainPlayer;

            BotDebugPlugin.LogSource.LogInfo("BotDebugComponent enabled");

            Settings.FontSize.SettingChanged += FontSize_SettingChanged;
        }

        public void OnDestroy()
        {
            Settings.FontSize.SettingChanged -= FontSize_SettingChanged;
        }

        // GUI.skin can only be used from OnGUI, so clear the style and let OnGUI create it again
        [HideFromIl2Cpp]
        private void FontSize_SettingChanged(object sender, EventArgs e)
        {
            guiStyle = null;
        }
        
        public void Dispose()
        {
            BotDebugPlugin.LogSource.LogInfo("BotDebugComponent disabled");
            Destroy(this);
        }

        private void CreateGuiStyle()
        {
            guiStyle = new GUIStyle(GUI.skin.box);
            guiStyle.alignment = TextAnchor.MiddleLeft;
            guiStyle.fontSize = Settings.FontSize.Value;
            guiStyle.margin = new RectOffset(3, 3, 3, 3);
            guiStyle.richText = true;
        }

        public void Update()
        {
            // Make sure we're enabled
            if (!Settings.Enable.Value || gameWorld == null)
            {
                return;
            }

            // Check if the user is hitting the Next Mode button
            if (Settings.NextModeKey.Value.IsDown())
            {
                Settings.ActiveMode.Value = Settings.ActiveMode.Value.Next();
                updateGuiPending = true;
            }
            else if (Settings.PrevModeKey.Value.IsDown())
            {
                Settings.ActiveMode.Value = Settings.ActiveMode.Value.Previous();
                updateGuiPending = true;
            }

            // Only update bot data once every second
            if (Time.time < nextUpdateTime)
            {
                return;
            }
            nextUpdateTime = Time.time + 1.0f;

#if DEBUG
            long startMem = GC.GetTotalMemory(false);
#endif

            // Add any missing bots to the dictionary, pulling the debug data from BSG classes
            foreach (Player player in gameWorld.AllAlivePlayersList)
            {
                var data = botSpawner.GetBotDebugData(localPlayer, player.ProfileId);
                if (!botMap.TryGetValue(player.ProfileId, out var botData))
                {
                    botData = new BotData();
                    botMap.Add(player.ProfileId, botData);
                }

                botData.SetData(data);
            }

            // Flag that the GUI needs to update its text
            updateGuiPending = true;

#if DEBUG
            memAllocUpdate += GC.GetTotalMemory(false) - startMem;
            if (Time.time - lastMemOutUpdate > memTimeframe)
            {
                BotDebugPlugin.LogSource.LogDebug($"Update Memory Allocated ({memTimeframe}s): {Math.Floor(memAllocUpdate / 1024f)} KiB");
                memAllocUpdate = 0;
                lastMemOutUpdate = Time.time;
            }
#endif
        }

        private void OnGUI()
        {
            if (!Settings.Enable.Value)
            {
                return;
            }

#if DEBUG
            long startMem = GC.GetTotalMemory(false);
#endif

            if (guiStyle == null)
            {
                CreateGuiStyle();
            }

            Camera camera = Camera.main;
            if (camera == null)
            {
                return;
            }

            bool isScoped = TryGetScope(camera, out Camera scopeCamera, out Vector2 scopeCenter, out Vector2 scopeSize);

            foreach (var bot in botMap)
            {
                var debugBotStruct = bot.Value.Data;
                if (!debugBotStruct.InitedBotData) continue;
                var playerOwner = debugBotStruct.PlayerOwner;
                IAIData aiData = playerOwner?.AIData;

                if (aiData?.BotOwner == null)
                {
                    deadList.Add(bot.Key);
                    continue;
                }

                // If the bot hasn't been updated in over 3 seconds, it's dead Jim, remove it
                if (Time.time - bot.Value.LastUpdate >= 3f)
                {
                    deadList.Add(bot.Key);
                    continue;
                }

                // Make sure we have a GuiContent object for this bot
                if (bot.Value.GuiContent == null)
                {
                    bot.Value.GuiContent = new GUIContent();
                }

                // Only draw the bot data if it's visible on screen
                IPlayer iPlayer = playerOwner.iPlayer;
                Vector3 aboveBotHeadPos = iPlayer.Position + (Vector3.up * 1.5f);
                Vector3 screenPos = GetScreenPosition(camera, aboveBotHeadPos);
                if (isScoped)
                {
                    Vector3 scopeViewPos = scopeCamera.WorldToViewportPoint(aboveBotHeadPos);
                    Vector2 scopeOffset = new Vector2(scopeViewPos.x - 0.5f, scopeViewPos.y - 0.5f);
                    if (scopeViewPos.z > 0 && scopeOffset.sqrMagnitude <= 0.25f)
                    {
                        // Visible through the scope, so draw at the magnified position
                        screenPos = new Vector3(scopeCenter.x + (scopeOffset.x * scopeSize.x), scopeCenter.y + (scopeOffset.y * scopeSize.y), scopeViewPos.z);
                    }
                    else
                    {
                        // Hidden behind the scope's lens, as the lens is showing something else there
                        float lensX = (screenPos.x - scopeCenter.x) / scopeSize.x;
                        float lensY = (screenPos.y - scopeCenter.y) / scopeSize.y;
                        if ((lensX * lensX) + (lensY * lensY) <= 0.25f) continue;
                    }
                }

                if (screenPos.z > 0)
                {
                    if (updateGuiPending)
                    {
                        StringBuilder botInfoStringBuilder = BotInfo.GetInfoText(debugBotStruct, localPlayer, Settings.ActiveMode.Value);
                        if (botInfoStringBuilder != null)
                        {
                            bot.Value.GuiContent.text = botInfoStringBuilder.ToString().TrimEnd(Environment.NewLine.ToCharArray());
                        }
                        else
                        {
                            bot.Value.GuiContent.text = "";
                        }
                    }

                    int dist = Mathf.RoundToInt((iPlayer.Position - localPlayer.Transform.position).magnitude);
                    if (bot.Value.GuiContent.text.Length > 0 && dist < Settings.MaxDrawDistance.Value)
                    {
                        Vector2 guiSize = guiStyle.CalcSize(bot.Value.GuiContent);
                        bot.Value.GuiRect.x = screenPos.x - (guiSize.x / 2);
                        bot.Value.GuiRect.y = Screen.height - (screenPos.y + guiSize.y);
                        bot.Value.GuiRect.size = guiSize;

                        GUI.Box(bot.Value.GuiRect, bot.Value.GuiContent, guiStyle);
                    }
                }
            }
            updateGuiPending = false;

            // Remove any dead bots, just to save processing later
            foreach (string deadBotKey in deadList)
            {
                botMap.Remove(deadBotKey);
            }
            deadList.Clear();

#if DEBUG
            memAllocGui += GC.GetTotalMemory(false) - startMem;
            if (Time.time - lastMemOutGui > memTimeframe)
            {
                BotDebugPlugin.LogSource.LogDebug($"GUI Memory Allocated ({memTimeframe}s): {Math.Floor(memAllocGui / 1024f)} KiB");
                memAllocGui = 0;
                lastMemOutGui = Time.time;
            }
#endif
        }

        // Go through the viewport position, as DLSS and FSR make the camera's pixel size differ from the screen's
        [HideFromIl2Cpp]
        private static Vector3 GetScreenPosition(Camera camera, Vector3 worldPos)
        {
            Vector3 viewPos = camera.WorldToViewportPoint(worldPos);
            return new Vector3(viewPos.x * Screen.width, viewPos.y * Screen.height, viewPos.z);
        }

        /// <summary>
        /// Magnified scopes are drawn by their own camera onto the scope's lens. Get that camera, and the
        /// center and size of the image it draws in screen pixels. Returns false if not looking through one
        /// </summary>
        [HideFromIl2Cpp]
        private static bool TryGetScope(Camera mainCamera, out Camera scopeCamera, out Vector2 center, out Vector2 size)
        {
            scopeCamera = null;
            center = default;
            size = default;

            // The current sight is only set while aiming through a scope that uses the optic camera
            IOpticCameraManager opticManager = CameraManager.Instance?.OpticCameraManager;
            OpticSight sight = opticManager?.CurrentOpticSight;
            if (sight == null)
            {
                return false;
            }

            scopeCamera = opticManager.Camera;
            if (scopeCamera == null)
            {
                return false;
            }

            // Some optics fill the screen instead of being drawn on a lens
            if (opticManager.TryCast<OpticCameraManagerRs>()?._isScreenMode == true)
            {
                center = new Vector2(Screen.width / 2f, Screen.height / 2f);
                size = new Vector2(Screen.height * scopeCamera.aspect, Screen.height);
                return true;
            }

            Renderer lens = sight.LensRenderer;
            Mesh lensMesh = lens?.GetComponent<MeshFilter>()?.sharedMesh;
            if (lensMesh == null)
            {
                return false;
            }

            Transform lensTransform = lens.transform;
            Bounds bounds = lensMesh.bounds;
            Vector3 lensCenter = GetScreenPosition(mainCamera, lensTransform.TransformPoint(bounds.center));
            if (lensCenter.z <= 0)
            {
                return false;
            }

            // The lens is a flat disc facing the camera, so its longest axis on screen is its diameter
            float diameter = 0f;
            for (int axis = 0; axis < 3; axis++)
            {
                Vector3 extent = Vector3.zero;
                extent[axis] = bounds.extents[axis];
                Vector3 start = GetScreenPosition(mainCamera, lensTransform.TransformPoint(bounds.center - extent));
                Vector3 end = GetScreenPosition(mainCamera, lensTransform.TransformPoint(bounds.center + extent));
                diameter = Mathf.Max(diameter, new Vector2(end.x - start.x, end.y - start.y).magnitude);
            }

            center = new Vector2(lensCenter.x, lensCenter.y);
            size = new Vector2(diameter, diameter);
            return diameter > 0f;
        }

        public static void Enable()
        {
            if (Singleton<IBotGame>.Instantiated)
            {
                var gameWorld = Singleton<GameWorld>.Instance;

                if (gameWorld.gameObject.GetComponent<BotDebugComponent>() == null)
                {
                    gameWorld.gameObject.AddComponent<BotDebugComponent>();
                }
            }
        }

        public static void Disable()
        {
            if (Singleton<IBotGame>.Instantiated)
            {
                var gameWorld = Singleton<GameWorld>.Instance;
                gameWorld.GetComponent<BotDebugComponent>()?.Dispose();
            }
        }

        internal class BotData
        {
            public void SetData(DebugBotStruct botData)
            {
                LastUpdate = Time.time;
                Data = botData;
            }

            public float LastUpdate;
            public DebugBotStruct Data;
            public GUIContent GuiContent;
            public Rect GuiRect;
        }
    }


}
