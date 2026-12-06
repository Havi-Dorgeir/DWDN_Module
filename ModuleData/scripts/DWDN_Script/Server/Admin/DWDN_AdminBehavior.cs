using System;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using DWDN_Script.Common.Network;

namespace DWDN_Script.Server.Admin
{
    /// <summary>
    /// Миссионный серверный компонент DWDN Admin Tools.
    /// Регистрирует обработчик RequestAdminActionMessage через проверенный DWDN_NetworkHelper
    /// в OnBehaviorInitialize / EarlyStart / AfterStart (паттерн DWDN_ServerLoadoutBehavior),
    /// гарантируя работу на сервере и при старте, и после любой смены карты.
    /// </summary>
    public class DWDN_AdminBehavior : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        private float _tickTimer = 0f;
        private bool _handlerRegistered = false;

        public override void OnBehaviorInitialize()
        {
            base.OnBehaviorInitialize();
            EnsureHandlerRegistered();
        }

        public override void EarlyStart()
        {
            base.EarlyStart();
            EnsureHandlerRegistered();
        }

        public override void AfterStart()
        {
            base.AfterStart();
            EnsureHandlerRegistered();
        }

        private void EnsureHandlerRegistered()
        {
            if (_handlerRegistered) return;
            if (GameNetwork.IsServer)
            {
                DWDN_AdminService.Initialize();
                DWDN_NetworkHelper.RegisterClientMessageHandler<RequestAdminActionMessage>(HandleClientEventRequestAdminAction);
                _handlerRegistered = true;
                Debug.Print("[DWDN Admin] Обработчик RequestAdminActionMessage зарегистрирован на сервере.");
            }
        }

        private void UnregisterHandler()
        {
            if (GameNetwork.IsServer && _handlerRegistered)
            {
                DWDN_NetworkHelper.UnregisterClientMessageHandler<RequestAdminActionMessage>(HandleClientEventRequestAdminAction);
                _handlerRegistered = false;
            }
        }

        private bool HandleClientEventRequestAdminAction(NetworkCommunicator peer, RequestAdminActionMessage message)
        {
            if (peer == null || message == null)
                return true;

            DWDN_AdminService.Initialize();

            // 1. Авторизация по паролю (доступна неавторизованным игрокам)
            if (string.Equals(message.Action, "login", StringComparison.OrdinalIgnoreCase))
            {
                bool success = DWDN_AdminService.TryLogin(peer, message.Argument);
                if (!success)
                {
                    DWDN_AdminService.SendToPeer(peer, "Неверный пароль администратора!");
                }
                return true;
            }

            // 2. Строгая проверка прав администратора
            if (!DWDN_AdminService.IsAdmin(peer))
            {
                if (peer.IsAdmin)
                {
                    DWDN_AdminService.SetPeerAdmin(peer, true);
                }
                else
                {
                    Debug.Print($"[DWDN Admin SECURITY WARNING] Unauthorized RequestAdminAction from {peer.UserName} (ID: {peer.VirtualPlayer?.Id}): Action={message.Action}");
                    DWDN_AdminService.SendToPeer(peer, "Доступ запрещен. Вы не являетесь администратором.");
                    return true;
                }
            }

            try
            {
                DWDN_AdminService.ExecuteAction(peer, message.Action, message.TargetPlayerId, message.Argument);
            }
            catch (Exception ex)
            {
                Debug.Print($"[DWDN Admin] Error executing action '{message.Action}': {ex.Message}");
            }

            return true;
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);

            if (!GameNetwork.IsServer)
                return;

            EnsureHandlerRegistered();

            if (Mission == null || Mission.CurrentState != Mission.State.Continuing)
                return;

            _tickTimer += dt;
            if (_tickTimer >= 0.5f)
            {
                _tickTimer = 0f;
                try
                {
                    DWDN_AdminService.TickMission(dt);
                }
                catch (Exception ex)
                {
                    Debug.Print($"[DWDN Admin] TickMission error: {ex.Message}");
                }
            }
        }

        protected override void OnEndMission()
        {
            UnregisterHandler();
            if (GameNetwork.IsServer)
            {
                DWDN_AdminService.ResetMissionState();
            }
            base.OnEndMission();
        }

        public override void OnRemoveBehavior()
        {
            UnregisterHandler();
            base.OnRemoveBehavior();
        }

        public override void OnAgentHit(Agent affectedAgent, Agent affectorAgent, in MissionWeapon affectorWeapon, in Blow blow, in AttackCollisionData attackCollisionData)
        {
            base.OnAgentHit(affectedAgent, affectorAgent, in affectorWeapon, in blow, in attackCollisionData);

            if (!GameNetwork.IsServer) return;
            try
            {
                if (affectedAgent == null || !affectedAgent.IsActive()) return;

                // Protect agents from damage during event pause
                if (DWDN_AdminService.IsEventPaused)
                {
                    affectedAgent.Health = affectedAgent.HealthLimit;
                    return;
                }

                // Protect agents during warmup if WarmupDamage is disabled
                if (!DWDN_AdminService.IsWarmupDamageEnabled)
                {
                    var warmup = Mission?.GetMissionBehavior<MultiplayerWarmupComponent>();
                    if (warmup != null && warmup.IsInWarmup)
                    {
                        affectedAgent.Health = affectedAgent.HealthLimit;
                        return;
                    }
                }

                // Restore health immediately for GodMode peers or their mounts
                NetworkCommunicator netPeer = affectedAgent.MissionPeer?.GetNetworkPeer();
                if (netPeer == null && affectedAgent.RiderAgent != null)
                {
                    netPeer = affectedAgent.RiderAgent.MissionPeer?.GetNetworkPeer();
                }

                if (netPeer != null && DWDN_AdminService.IsGodMode(netPeer))
                {
                    affectedAgent.Health = affectedAgent.HealthLimit;
                }
            }
            catch (Exception ex)
            {
                Debug.Print($"[DWDN Admin] OnAgentHit error: {ex.Message}");
            }
        }
    }
}
