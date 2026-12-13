using System.Reflection;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Multiplayer.GauntletUI.Mission;
using TaleWorlds.MountAndBlade.View.MissionViews;
using TaleWorlds.MountAndBlade.View.Screens;
using TaleWorlds.ScreenSystem;
using DWDN_Script.Client.UI;
using DWDN_Script.Client.UI.Admin;

namespace DWDN_Script.Client.Behaviors
{
    /// <summary>
    /// Клиентский сетевой компонент DWDN (архитектура LOTR / OMEE).
    /// Гарантирует чистое отключение нативного MissionGauntletClassLoadout
    /// и внедрение DWDN_SelectionMissionView в MissionScreen через AddMissionView.
    /// </summary>
    public class DWDN_ClientMissionComponent : MissionNetwork
    {
        private bool _installed;

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);
            InstallIfNeeded();
        }

        private void InstallIfNeeded()
        {
            if (_installed || Mission == null) return;

            ScreenBase topScreen = ScreenManager.TopScreen;
            MissionScreen screen = topScreen as MissionScreen ?? MissionState.Current?.Handler as MissionScreen;

            if (screen != null)
            {
                MissionGauntletClassLoadout vanillaLoadout = Mission.GetMissionBehavior<MissionGauntletClassLoadout>();
                if (vanillaLoadout != null)
                {
                    try
                    {
                        // Сбрасываем _tryToInitialize и закрываем до UnregisterView (пока MissionScreen != null),
                        // иначе OnMissionTick на следующем кадре вызовет OnToggled(true) при MissionScreen == null (NullReferenceException).
                        vanillaLoadout.OnTryToggle(false);
                        typeof(MissionGauntletClassLoadout)
                            .GetField("_tryToInitialize", BindingFlags.Instance | BindingFlags.NonPublic)
                            ?.SetValue(vanillaLoadout, false);

                        ((MissionView)vanillaLoadout).OnMissionScreenFinalize();
                        screen.UnregisterView((MissionView)vanillaLoadout);
                        Mission.RemoveMissionBehavior(vanillaLoadout);
                        Debug.Print("[DWDN] Ванильный MissionGauntletClassLoadout успешно подавлен (UnregisterView + RemoveMissionBehavior).");
                    }
                    catch (System.Exception ex)
                    {
                        Debug.Print($"[DWDN ERROR] Ошибка при подавлении ванильного loadout: {ex}");
                    }
                }

                if (Mission.GetMissionBehavior<DWDN_SelectionMissionView>() == null)
                {
                    try
                    {
                        screen.AddMissionView(new DWDN_SelectionMissionView());
                        Debug.Print("[DWDN] DWDN_SelectionMissionView успешно установлен через AddMissionView.");
                    }
                    catch (System.Exception ex)
                    {
                        Debug.Print($"[DWDN ERROR] Ошибка при установке DWDN_SelectionMissionView: {ex}");
                    }
                }

                if (Mission.GetMissionBehavior<DWDN_ArtilleryHitchView>() == null)
                {
                    try
                    {
                        screen.AddMissionView(new DWDN_ArtilleryHitchView());
                        Debug.Print("[DWDN] DWDN_ArtilleryHitchView успешно установлен через AddMissionView.");
                    }
                    catch (System.Exception ex)
                    {
                        Debug.Print($"[DWDN ERROR] Ошибка при установке DWDN_ArtilleryHitchView: {ex}");
                    }
                }

                if (Mission.GetMissionBehavior<DWDN_AdminMissionView>() == null)
                {
                    try
                    {
                        screen.AddMissionView(new DWDN_AdminMissionView());
                        Debug.Print("[DWDN] DWDN_AdminMissionView успешно установлен через AddMissionView.");
                    }
                    catch (System.Exception ex)
                    {
                        Debug.Print($"[DWDN ERROR] Ошибка при установке DWDN_AdminMissionView: {ex}");
                    }
                }

                if (Mission.GetMissionBehavior<DWDN_MinstrelView>() == null)
                {
                    try
                    {
                        screen.AddMissionView(new DWDN_MinstrelView());
                        Debug.Print("[DWDN] DWDN_MinstrelView успешно установлен через AddMissionView.");
                    }
                    catch (System.Exception ex)
                    {
                        Debug.Print($"[DWDN ERROR] Ошибка при установке DWDN_MinstrelView: {ex}");
                    }
                }

                // Suppress vanilla Cheer/Bark radial menu and install DWDN_EmoteView.
                var vanillaCheerViews = new System.Collections.Generic.List<MissionView>();
                var behaviors = Mission.MissionBehaviors;
                for (int i = 0; i < behaviors.Count; i++)
                {
                    if (behaviors[i] is MissionView mv)
                    {
                        string typeName = mv.GetType().Name;
                        if (mv is MissionMainAgentCheerBarkControllerView ||
                            typeName == "MissionGauntletMainAgentCheerControllerView")
                        {
                            vanillaCheerViews.Add(mv);
                        }
                    }
                }
                for (int i = 0; i < vanillaCheerViews.Count; i++)
                {
                    MissionView vanillaCheer = vanillaCheerViews[i];
                    try
                    {
                        vanillaCheer.OnMissionScreenFinalize();
                        screen.UnregisterView(vanillaCheer);
                        Mission.RemoveMissionBehavior(vanillaCheer);
                        Debug.Print($"[DWDN] Suppressed vanilla cheer view: {vanillaCheer.GetType().Name}");
                    }
                    catch (System.Exception ex)
                    {
                        Debug.Print($"[DWDN ERROR] Failed to suppress vanilla cheer view {vanillaCheer.GetType().Name}: {ex}");
                    }
                }

                if (Mission.GetMissionBehavior<DWDN_EmoteView>() == null)
                {
                    try
                    {
                        screen.AddMissionView(new DWDN_EmoteView());
                        Debug.Print("[DWDN] DWDN_EmoteView installed via AddMissionView.");
                    }
                    catch (System.Exception ex)
                    {
                        Debug.Print($"[DWDN ERROR] Failed to install DWDN_EmoteView: {ex}");
                    }
                }

                _installed = true;
            }
        }

        public override void OnRemoveBehavior()
        {
            _installed = false;
            base.OnRemoveBehavior();
        }

        protected override void OnEndMission()
        {
            _installed = false;
            base.OnEndMission();
        }
    }
}
