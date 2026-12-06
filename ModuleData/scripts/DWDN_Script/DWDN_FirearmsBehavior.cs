using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace DWDN_Script
{
    public class DWDN_FirearmsBehavior : MissionBehavior
    {
        public override MissionBehaviorType BehaviorType => MissionBehaviorType.Other;

        /// <summary>
        /// Feature toggle for enhanced client-side white black-powder smoke clouds.
        /// Set to false to compare with the legacy dust-burst effect.
        /// </summary>
        public static bool EnableEnhancedWhiteSmoke = true;

        /// <summary>
        /// Feature toggle for the 3-layer fiery muzzle flash (procedural 3D flame mesh + vanilla fire burst + point light).
        /// </summary>
        public static bool EnableEnhancedMuzzleFlash = true;

        /// <summary>
        /// Feature toggle for the 10% chance that a hand cannon shot penetrates a shield for 50% of normal damage.
        /// </summary>
        public static bool EnableHandCannonShieldPenetration = true;

        /// <summary>
        /// Feature toggle for the 5% chance that any damaging hand cannon hit knocks down an infantryman.
        /// </summary>
        public static bool EnableHandCannonInfantryKnockdown = true;

        public const float HandCannonShieldPenetrationChance = 0.10f;
        public const float HandCannonShieldPenetrationDamageMultiplier = 0.50f;
        public const float HandCannonInfantryKnockdownChance = 0.05f;
        private const float TrackedShotLifetimeSeconds = 15.0f;

        // Ванильные эффекты из Native/AssetPackages/particles.tpac (гарантированно доступны в релизном клиенте):
        // - psys_game_blacksmith_flame: 100% чистое полноразмерное кузнечное пламя (prt_shd_fire_1, local=true, vx=0, vy=0, vz=+0.35, 0 дыма!)
        // - invoker: сверхплотный симметричный факел пламени и огненных искр (prt_shd_fire_1, vx=0, vy=0, rate=150, life=0.40, qs=1.0)
        // - psys_game_metal_metal_coll: мгновенные горячие огненные искры (prt_shd_fire_1, alpha(0)=1.0, diffuse=10000, 0 дыма)
        // - psys_smoke: сферический дым (prt_shd_smoke_4, emit_at_once=true, bias=2.0, размер ~1.65м) — основа объема
        // - prt_steam_bath: чисто-белый пар с diffuse_multiplier=3.0 и низким wind_effect=0.30 — высветляет облако до белого
        // - psys_game_sparkle_a: мелкие пороховые искры
        private const string BlacksmithFlameParticle = "psys_game_blacksmith_flame";
        private const string DenseFlameJetParticle = "invoker";
        private const string FierySparksParticle = "psys_game_metal_metal_coll";
        private const string WhiteSmokeBurstParticle = "psys_smoke";
        private const string BrightWhiteSteamParticle = "prt_steam_bath";
        private const string MuzzleSparksParticle = "psys_game_sparkle_a";

        // position из OnAgentShootMissile уже соответствует AmmoOffset ручницы, поэтому вынос вперед минимальный
        private const float MuzzleForwardOffset = 0.08f;
        private const float FirstPersonExtraForwardOffset = 0.14f;

        private const int MaxActiveClouds = 16;
        private const int VolleyThrottleThreshold = 6;
        private const int MaxActiveFlashLights = 4;
        private const float LightDistanceSq = 35f * 35f;
        private const float FullDetailDistanceSq = 45f * 45f;
        private const float MediumDetailDistanceSq = 95f * 95f;
        private const float MaxVisibleDistanceSq = 145f * 145f;

        private sealed class SmokeCloudInstance
        {
            public GameEntity CloudEntity;
            public GameEntity FlashMeshEntity;
            public Mesh FlashMesh;
            public MatrixFrame FlashMeshBaseFrame;
            public readonly List<ParticleSystem> SlowSmokeBursts = new List<ParticleSystem>(8);
            public readonly List<ParticleSystem> BrightWhiteSteams = new List<ParticleSystem>(3);
            public readonly List<ParticleSystem> MuzzleFlames = new List<ParticleSystem>(3);
            public Light FlashLight;
            public float FlashLightPeakIntensity;

            public float Age;
            public float FlashMeshDuration;
            public float FlameBrakeTime;
            public float FlameEmitDuration;
            public float FlameCutoffDuration;
            public float SteamEmitDuration;
            public float FlashLightDuration;
            public float HangBrakeTime;
            public float MaxLifetime;
            public bool FlashMeshHidden;
            public bool FlameBraked;
            public bool FlameStopped;
            public bool FlameHidden;
            public bool SteamStopped;
            public bool FlashLightOff;
            public bool HangBrakeApplied;
        }

        private sealed class TrackedHandCannonShot
        {
            public Agent Shooter;
            public ItemObject WeaponItem;
            public WeaponComponentData WeaponComponent;
            public float SpawnTime;
            public float LaunchSpeed;
            public float BaseDamage;
            public bool KnockdownRolled;
        }

        private struct PendingHandCannonBlow
        {
            public Agent Attacker;
            public Agent Victim;
            public ItemObject WeaponItem;
            public WeaponComponentData WeaponComponent;
            public int MissileIndex;
            public Vec3 StartingPosition;
            public Vec3 HitPosition;
            public Vec3 Velocity;
            public Vec3 Direction;
            public BoneBodyPartType BodyPart;
            public sbyte BoneIndex;
            public int Damage;
            public DamageTypes DamageType;
            public bool KnockDown;
            public bool CompensateOneHp;
        }

        private readonly List<SmokeCloudInstance> _activeClouds = new List<SmokeCloudInstance>(MaxActiveClouds);
        private readonly Dictionary<int, TrackedHandCannonShot> _trackedHandCannonShots = new Dictionary<int, TrackedHandCannonShot>();
        private readonly List<int> _expiredShotIds = new List<int>();
        private readonly List<PendingHandCannonBlow> _pendingBlows = new List<PendingHandCannonBlow>();
        private readonly Random _rng = new Random();
        private Material _cachedFlashMaterial;
        private bool _isRegisteringSyntheticBlow;

        // Sound event IDs (cached)
        private int _soundCrack = -1;
        private int _soundPop = -1;
        private bool _soundsInitialized = false;

        private void InitializeSounds()
        {
            if (_soundsInitialized) return;

            // Light, sharp gunpowder crack and pop (handgonne sound)
            _soundCrack = SoundEvent.GetEventIdFromString("event:/mission/combat/impact/ballista_missile/stone");
            _soundPop = SoundEvent.GetEventIdFromString("event:/mission/combat/impact/missile/pot_breakable");
            _soundsInitialized = true;
        }

        private static bool IsHandCannon(ItemObject item)
        {
            if (item == null || string.IsNullOrEmpty(item.StringId))
                return false;

            // Only the hand cannon currently assigned in the hand-cannon shooter loadout (dwdn_loadouts.xml).
            return item.StringId.Equals("hand_cannon", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsKnockdownEligibleInfantry(Agent agent)
        {
            return agent != null && agent.IsActive() && agent.IsHuman && !agent.IsMount && !agent.HasMount;
        }

        private bool IsFirearm(ItemObject item)
        {
            if (item == null) return false;
            string id = item.StringId;
            if (string.IsNullOrEmpty(id)) return false;

            return id.Equals("hand_cannon", StringComparison.OrdinalIgnoreCase) ||
                   id.Equals("mp_gun_prototype", StringComparison.OrdinalIgnoreCase) ||
                   id.IndexOf("cannon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("bombard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("handgonne", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("firearm", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public override void OnAgentShootMissile(
            Agent shooterAgent,
            EquipmentIndex weaponIndex,
            Vec3 position,
            Vec3 velocity,
            Mat3 orientation,
            bool hasRigidBody,
            int forcedMissileIndex)
        {
            base.OnAgentShootMissile(shooterAgent, weaponIndex, position, velocity, orientation, hasRigidBody, forcedMissileIndex);

            if (shooterAgent == null || Mission == null)
                return;

            if (weaponIndex < EquipmentIndex.WeaponItemBeginSlot || weaponIndex >= EquipmentIndex.NumAllWeaponSlots)
                return;

            MissionWeapon weapon = shooterAgent.Equipment[weaponIndex];
            if (weapon.IsEmpty || weapon.Item == null || !IsFirearm(weapon.Item))
                return;

            // Server-authoritative tracking of hand cannon missiles for shield penetration and infantry knockdown.
            if (!GameNetwork.IsClient
                && (EnableHandCannonShieldPenetration || EnableHandCannonInfantryKnockdown)
                && IsHandCannon(weapon.Item))
            {
                TrackHandCannonShot(shooterAgent, in weapon, velocity, forcedMissileIndex);
            }

            // Направление ствола берем из LookDirection (синхронизируется по сети и не искажается разбросом accuracy="18")
            Vec3 forward = shooterAgent.LookDirection;
            if (forward.LengthSquared > 0.001f)
            {
                forward.Normalize();
            }
            else if (orientation.f.LengthSquared > 0.001f)
            {
                forward = orientation.f.NormalizedCopy();
            }
            else
            {
                forward = velocity.NormalizedCopy();
            }

            // position уже соответствует точке вылета снаряда (AmmoOffset), поэтому добавляем лишь небольшой вынос к срезу ствола
            float muzzleOffset = MuzzleForwardOffset + (shooterAgent.IsMainAgent ? FirstPersonExtraForwardOffset : 0f);
            Vec3 muzzlePos = position + forward * muzzleOffset;
            Mat3 flashBasis = BuildForwardAsUpBasis(forward);
            MatrixFrame muzzleFrame = new MatrixFrame(flashBasis, muzzlePos);

            if (!GameNetwork.IsDedicatedServer)
            {
                InitializeSounds();

                // ==========================================
                // 1. "ЛЕГКИЙ БАХ" — Clean, crisp handgonne gunshot
                // ==========================================
                if (_soundCrack != -1)
                {
                    Mission.MakeSound(_soundCrack, muzzlePos, false, true, shooterAgent.Index, -1);
                }
                if (_soundPop != -1)
                {
                    Mission.MakeSound(_soundPop, muzzlePos, false, true, shooterAgent.Index, -1);
                }

                // ==========================================
                // 2. ОГНЕННАЯ ДУЛЬНАЯ ВСПЫШКА И ОБЛАКО БЕЛОГО ПОРОХОВОГО ДЫМА
                // ==========================================
                if (EnableEnhancedWhiteSmoke)
                {
                    SpawnEnhancedWhiteSmoke(muzzlePos, position, forward, flashBasis);
                }
                else
                {
                    SpawnLegacySmoke(muzzleFrame, muzzlePos, position, forward, orientation);
                }
            }

            // NOTE: Мы не спавним сторонние AddCustomMissile на сервере, так как нативный выстрел
            // движка Bannerlord уже идеально выпускает свинцовую пулю (165 урона, пробитие щитов).
            // Это гарантирует 100% стабильность выделенного сервера при любых залпах.
        }

        private void TrackHandCannonShot(Agent shooterAgent, in MissionWeapon weapon, Vec3 velocity, int forcedMissileIndex)
        {
            int missileIndex = forcedMissileIndex;
            if (missileIndex < 0 && Mission.MissilesList != null && Mission.MissilesList.Count > 0)
            {
                missileIndex = Mission.MissilesList[Mission.MissilesList.Count - 1].Index;
            }

            if (missileIndex < 0)
                return;

            float weaponDamage = weapon.CurrentUsageItem != null ? weapon.CurrentUsageItem.ThrustDamage : 110f;
            float ammoDamage = (!weapon.AmmoWeapon.IsEmpty && weapon.AmmoWeapon.CurrentUsageItem != null)
                ? weapon.AmmoWeapon.CurrentUsageItem.ThrustDamage
                : 15f;
            float launchSpeed = velocity.Length > 1f
                ? velocity.Length
                : (weapon.CurrentUsageItem != null && weapon.CurrentUsageItem.MissileSpeed > 1 ? weapon.CurrentUsageItem.MissileSpeed : 135f);

            _trackedHandCannonShots[missileIndex] = new TrackedHandCannonShot
            {
                Shooter = shooterAgent,
                WeaponItem = weapon.Item,
                WeaponComponent = weapon.CurrentUsageItem,
                SpawnTime = Mission.CurrentTime,
                LaunchSpeed = launchSpeed,
                BaseDamage = weaponDamage + ammoDamage,
                KnockdownRolled = false
            };
        }

        public override void OnMissileHit(Agent attacker, Agent victim, bool isCanceled, AttackCollisionData collisionData)
        {
            base.OnMissileHit(attacker, victim, isCanceled, collisionData);

            if (GameNetwork.IsClient || isCanceled || Mission == null || Mission.CurrentState != Mission.State.Continuing)
                return;

            int missileIndex = collisionData.AffectorWeaponSlotOrMissileIndex;
            if (!_trackedHandCannonShots.TryGetValue(missileIndex, out TrackedHandCannonShot shot))
                return;

            // Remove on terminal missile impact callback (never in OnMissileRemoved, which fires earlier).
            _trackedHandCannonShots.Remove(missileIndex);

            if (!EnableHandCannonShieldPenetration)
                return;

            bool hitShield = collisionData.AttackBlockedWithShield || collisionData.CollidedWithShieldOnBack;
            if (!hitShield)
                return;

            if (victim == null || !victim.IsActive() || !victim.IsHuman || victim.Health <= 0f)
                return;

            Agent effectiveAttacker = attacker ?? shot.Shooter;
            if (effectiveAttacker != null && !victim.IsEnemyOf(effectiveAttacker))
                return;

            if (_rng.NextDouble() >= HandCannonShieldPenetrationChance)
                return;

            BoneBodyPartType bodyPart = collisionData.VictimHitBodyPart != BoneBodyPartType.None
                ? collisionData.VictimHitBodyPart
                : BoneBodyPartType.Chest;

            int penetratingDamage = ComputeShieldPenetrationDamage(victim, in collisionData, shot, bodyPart);
            bool knockDown = EnableHandCannonInfantryKnockdown
                && IsKnockdownEligibleInfantry(victim)
                && _rng.NextDouble() < HandCannonInfantryKnockdownChance;

            Vec3 direction = collisionData.MissileVelocity.LengthSquared > 0.001f
                ? collisionData.MissileVelocity.NormalizedCopy()
                : (effectiveAttacker != null ? (victim.Position - effectiveAttacker.Position).NormalizedCopy() : Vec3.Forward);

            Vec3 hitPos = collisionData.CollisionGlobalPosition.IsNonZero
                ? collisionData.CollisionGlobalPosition
                : victim.GetChestGlobalPosition();

            _pendingBlows.Add(new PendingHandCannonBlow
            {
                Attacker = effectiveAttacker,
                Victim = victim,
                WeaponItem = shot.WeaponItem,
                WeaponComponent = shot.WeaponComponent,
                MissileIndex = missileIndex,
                StartingPosition = collisionData.MissileStartingPosition,
                HitPosition = hitPos,
                Velocity = collisionData.MissileVelocity,
                Direction = direction,
                BodyPart = bodyPart,
                BoneIndex = collisionData.CollisionBoneIndex >= 0 ? collisionData.CollisionBoneIndex : (sbyte)0,
                Damage = penetratingDamage,
                DamageType = DamageTypes.Pierce,
                KnockDown = knockDown,
                CompensateOneHp = false
            });
        }

        public override void OnAgentHit(
            Agent affectedAgent,
            Agent affectorAgent,
            in MissionWeapon affectorWeapon,
            in Blow blow,
            in AttackCollisionData attackCollisionData)
        {
            base.OnAgentHit(affectedAgent, affectorAgent, in affectorWeapon, in blow, in attackCollisionData);

            if (GameNetwork.IsClient || _isRegisteringSyntheticBlow || !EnableHandCannonInfantryKnockdown)
                return;

            if (Mission == null || Mission.CurrentState != Mission.State.Continuing)
                return;

            if (!attackCollisionData.IsMissile)
                return;

            // Shield hits are handled in OnMissileHit; if shield penetration procs, knockdown is rolled on that same blow.
            if (attackCollisionData.AttackBlockedWithShield || attackCollisionData.CollidedWithShieldOnBack)
                return;

            if (blow.InflictedDamage <= 0)
                return;

            if (!IsKnockdownEligibleInfantry(affectedAgent))
                return;

            // Skip synthetic 1-damage knockdown blow if the target is already dead or at <= 1 HP.
            if (affectedAgent.Health <= 1f)
                return;

            int missileIndex = attackCollisionData.AffectorWeaponSlotOrMissileIndex;
            if (!_trackedHandCannonShots.TryGetValue(missileIndex, out TrackedHandCannonShot shot) || shot.KnockdownRolled)
                return;

            shot.KnockdownRolled = true;

            if (_rng.NextDouble() >= HandCannonInfantryKnockdownChance)
                return;

            Vec3 direction = blow.Direction.LengthSquared > 0.001f
                ? blow.Direction.NormalizedCopy()
                : (attackCollisionData.MissileVelocity.LengthSquared > 0.001f
                    ? attackCollisionData.MissileVelocity.NormalizedCopy()
                    : Vec3.Forward);

            Vec3 hitPos = blow.GlobalPosition.IsNonZero
                ? blow.GlobalPosition
                : affectedAgent.GetChestGlobalPosition();

            _pendingBlows.Add(new PendingHandCannonBlow
            {
                Attacker = affectorAgent ?? shot.Shooter,
                Victim = affectedAgent,
                WeaponItem = shot.WeaponItem,
                WeaponComponent = shot.WeaponComponent,
                MissileIndex = missileIndex,
                StartingPosition = attackCollisionData.MissileStartingPosition,
                HitPosition = hitPos,
                Velocity = attackCollisionData.MissileVelocity,
                Direction = direction,
                BodyPart = blow.VictimBodyPart != BoneBodyPartType.None ? blow.VictimBodyPart : BoneBodyPartType.Chest,
                BoneIndex = blow.BoneIndex >= 0 ? blow.BoneIndex : (sbyte)0,
                Damage = 1,
                DamageType = DamageTypes.Blunt,
                KnockDown = true,
                CompensateOneHp = true
            });
        }

        public override void OnPreMissionTick(float dt)
        {
            base.OnPreMissionTick(dt);

            if (GameNetwork.IsClient || _pendingBlows.Count == 0 || Mission == null || Mission.CurrentState != Mission.State.Continuing)
                return;

            int count = _pendingBlows.Count;
            _isRegisteringSyntheticBlow = true;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    ApplyPendingBlow(_pendingBlows[i]);
                }
            }
            finally
            {
                _isRegisteringSyntheticBlow = false;
                _pendingBlows.Clear();
            }
        }

        private static int ComputeShieldPenetrationDamage(
            Agent victim,
            in AttackCollisionData collisionData,
            TrackedHandCannonShot shot,
            BoneBodyPartType bodyPart)
        {
            float baseDamage = collisionData.MissileTotalDamage > 0f
                ? collisionData.MissileTotalDamage
                : shot.BaseDamage;

            float startSpeed = collisionData.MissileStartingBaseSpeed > 1f
                ? collisionData.MissileStartingBaseSpeed
                : shot.LaunchSpeed;
            float impactSpeed = (collisionData.MissileVelocity - collisionData.VictimAgentCurVelocity).Length;

            float magnitude = baseDamage;
            if (startSpeed > 1f && impactSpeed > 1f)
            {
                float speedRatio = Math.Max(0.25f, Math.Min(1.35f, impactSpeed / startSpeed));
                magnitude = baseDamage * speedRatio * speedRatio;
            }

            float armorEffectiveness = Math.Max(0f, victim.GetBaseArmorEffectivenessForBodyPart(bodyPart));
            float rawDamage;
            if (MissionGameModels.Current != null && MissionGameModels.Current.StrikeMagnitudeModel != null)
            {
                rawDamage = MissionGameModels.Current.StrikeMagnitudeModel.ComputeRawDamage(
                    DamageTypes.Pierce,
                    magnitude,
                    armorEffectiveness,
                    1.0f);
            }
            else
            {
                rawDamage = magnitude * (100f / (100f + armorEffectiveness));
            }

            return Math.Max(1, (int)Math.Round(rawDamage * HandCannonShieldPenetrationDamageMultiplier));
        }

        private static void ApplyPendingBlow(in PendingHandCannonBlow pending)
        {
            Agent victim = pending.Victim;
            if (victim == null || !victim.IsActive() || !victim.IsHuman || victim.Health <= 0f)
                return;

            try
            {
                if (pending.CompensateOneHp)
                {
                    if (!IsKnockdownEligibleInfantry(victim) || victim.Health <= 1f)
                        return;

                    // Agent.HandleBlow drops 0-damage blows; restore 1 HP beforehand so knockdown causes 0 net extra HP loss.
                    victim.Health = Math.Min(victim.HealthLimit, victim.Health + 1f);
                }

                BlowFlags flags = BlowFlags.None;
                if (pending.KnockDown)
                    flags |= BlowFlags.KnockDown;
                if (pending.CompensateOneHp)
                    flags |= BlowFlags.NoSound;

                Blow blow = new Blow(pending.Attacker != null ? pending.Attacker.Index : -1)
                {
                    DamageType = pending.DamageType,
                    BlowFlag = flags,
                    GlobalPosition = pending.HitPosition,
                    Direction = pending.Direction,
                    SwingDirection = pending.Direction,
                    BaseMagnitude = pending.Damage,
                    InflictedDamage = pending.Damage,
                    VictimBodyPart = pending.BodyPart,
                    BoneIndex = pending.BoneIndex,
                    DamageCalculated = true
                };

                if (pending.WeaponItem != null && pending.WeaponComponent != null)
                {
                    blow.WeaponRecord.FillAsMissileBlow(
                        pending.WeaponItem,
                        pending.WeaponComponent,
                        pending.MissileIndex,
                        -1,
                        pending.StartingPosition,
                        pending.HitPosition,
                        pending.Velocity);
                }

                AttackCollisionData syntheticCollision = default;
                victim.RegisterBlow(blow, in syntheticCollision);
            }
            catch
            {
                // Guard against native engine exceptions on edge-case agent teardown.
            }
        }

        private void CleanupExpiredHandCannonShots()
        {
            if (_trackedHandCannonShots.Count == 0 || Mission == null)
                return;

            float now = Mission.CurrentTime;
            _expiredShotIds.Clear();
            foreach (KeyValuePair<int, TrackedHandCannonShot> kvp in _trackedHandCannonShots)
            {
                if (now - kvp.Value.SpawnTime > TrackedShotLifetimeSeconds)
                {
                    _expiredShotIds.Add(kvp.Key);
                }
            }

            for (int i = 0; i < _expiredShotIds.Count; i++)
            {
                _trackedHandCannonShots.Remove(_expiredShotIds[i]);
            }
            _expiredShotIds.Clear();
        }

        private void SpawnLegacySmoke(MatrixFrame muzzleFrame, Vec3 muzzlePos, Vec3 shotPos, Vec3 forward, Mat3 orientation)
        {
            Mission.AddParticleSystemBurstByName("psys_game_stone_dust_a", muzzleFrame, false);
            Mission.AddParticleSystemBurstByName("psys_siege_door_falling_dust", muzzleFrame, false);

            MatrixFrame smokePlume1 = new MatrixFrame(orientation, muzzlePos + forward * 0.60f);
            Mission.AddParticleSystemBurstByName("psys_game_stone_dust_a", smokePlume1, false);

            MatrixFrame smokePlume2 = new MatrixFrame(orientation, muzzlePos + forward * 1.20f);
            Mission.AddParticleSystemBurstByName("psys_game_stone_dust_a", smokePlume2, false);

            Mission.AddParticleSystemBurstByName(MuzzleSparksParticle, muzzleFrame, false);

            MatrixFrame touchHoleFrame = new MatrixFrame(orientation, shotPos - forward * 0.10f + new Vec3(0f, 0f, 0.04f));
            Mission.AddParticleSystemBurstByName("psys_game_stone_dust_a", touchHoleFrame, false);
        }

        private Vec3 RandomJitter(float radius)
        {
            float rx = ((float)_rng.NextDouble() * 2f - 1f) * radius;
            float ry = ((float)_rng.NextDouble() * 2f - 1f) * radius;
            float rz = ((float)_rng.NextDouble() * 2f - 1f) * radius;
            return new Vec3(rx, ry, rz);
        }

        private static Mat3 BuildForwardAsUpBasis(Vec3 forward)
        {
            Vec3 u = forward.LengthSquared > 0.001f ? forward.NormalizedCopy() : Vec3.Forward;
            Vec3 refAxis = Math.Abs(u.z) < 0.95f ? Vec3.Up : Vec3.Forward;
            Vec3 s = Vec3.CrossProduct(u, refAxis).NormalizedCopy();
            Vec3 f = Vec3.CrossProduct(u, s).NormalizedCopy();
            return new Mat3(s, f, u);
        }

        private int CountActiveFlashLights()
        {
            int count = 0;
            for (int i = 0; i < _activeClouds.Count; i++)
            {
                if (!_activeClouds[i].FlashLightOff && _activeClouds[i].FlashLight != null)
                {
                    count++;
                }
            }
            return count;
        }

        private Material GetOrCreateFlashMaterial()
        {
            if (_cachedFlashMaterial != null && _cachedFlashMaterial.IsValid)
                return _cachedFlashMaterial;

            try
            {
                Material baseMat = Material.GetFromResource("vertex_color_lighting_off");
                if (baseMat == null || !baseMat.IsValid)
                    baseMat = Material.GetFromResource("plain_white_noshadow");
                if (baseMat == null || !baseMat.IsValid)
                    baseMat = Material.GetDefaultMaterial();
                if (baseMat == null || !baseMat.IsValid)
                    return null;

                Material mat = baseMat.CreateCopy();
                if (mat == null || !mat.IsValid)
                    return null;

                mat.SetAlphaBlendMode(Material.MBAlphaBlendMode.Add);
                mat.Flags = mat.Flags
                    | MaterialFlags.TwoSided
                    | MaterialFlags.DontCastShadow
                    | MaterialFlags.NoModifyDepthBuffer
                    | MaterialFlags.RequiresForwardRendering;

                _cachedFlashMaterial = mat;
                return _cachedFlashMaterial;
            }
            catch
            {
                return null;
            }
        }

        private Mesh CreateMuzzleFlashMesh()
        {
            Material mat = GetOrCreateFlashMaterial();
            if (mat == null)
                return null;

            try
            {
                Mesh mesh = Mesh.CreateMeshWithMaterial(mat);
                if (mesh == null)
                    return null;

                // ARGB цвета для аддитивного свечения: бело-золотое ядро -> ярко-оранжевое тело -> прозрачно-красные кончики
                const uint coreColor = 0xFFFFF4C0u;
                const uint midColor = 0xFFFF8818u;
                const uint tipColor = 0x00C82000u;

                Vec2 uv0 = new Vec2(0.5f, 0.5f);
                UIntPtr lockHandle = mesh.LockEditDataWrite();
                try
                {
                    // 1. 8 радиальных языков пламени вдоль +Z (ось ствола) длиной 2.0..2.7 м (увеличено ~2x)
                    const int jetCount = 8;
                    for (int i = 0; i < jetCount; i++)
                    {
                        float angle = (float)(i * Math.PI / jetCount);
                        float cos = (float)Math.Cos(angle);
                        float sin = (float)Math.Sin(angle);
                        float len = 2.00f + (float)_rng.NextDouble() * 0.70f;
                        float halfW = 0.42f + (float)_rng.NextDouble() * 0.14f;
                        float midZ = len * 0.36f;

                        Vec3 pBase = new Vec3(0f, 0f, 0.02f);
                        Vec3 pSideL = new Vec3(cos * halfW, sin * halfW, midZ);
                        Vec3 pSideR = new Vec3(-cos * halfW, -sin * halfW, midZ);
                        Vec3 pTip = new Vec3(0f, 0f, len);

                        // Передняя и задняя половины ромба-языка пламени (плавный градиент от ядра к острию)
                        mesh.AddTriangleWithVertexColors(pBase, pSideL, pSideR, uv0, uv0, uv0, coreColor, midColor, midColor, lockHandle);
                        mesh.AddTriangleWithVertexColors(pSideL, pTip, pSideR, uv0, uv0, uv0, midColor, tipColor, midColor, lockHandle);
                    }

                    // 2. Фронтальная 6-лучевая «звезда» у дульного среза (отлично читается спереди и под острым углом)
                    const int starRays = 6;
                    Vec3 starCenter = new Vec3(0f, 0f, 0.05f);
                    for (int i = 0; i < starRays; i++)
                    {
                        float a = (float)(i * 2.0 * Math.PI / starRays);
                        float aSpread = 0.28f;
                        float rOut = 0.60f + (float)_rng.NextDouble() * 0.22f;
                        float rInner = 0.18f;

                        Vec3 pL = new Vec3((float)Math.Cos(a - aSpread) * rInner, (float)Math.Sin(a - aSpread) * rInner, 0.06f);
                        Vec3 pR = new Vec3((float)Math.Cos(a + aSpread) * rInner, (float)Math.Sin(a + aSpread) * rInner, 0.06f);
                        Vec3 pTip = new Vec3((float)Math.Cos(a) * rOut, (float)Math.Sin(a) * rOut, 0.14f);

                        mesh.AddTriangleWithVertexColors(starCenter, pL, pTip, uv0, uv0, uv0, coreColor, midColor, tipColor, lockHandle);
                        mesh.AddTriangleWithVertexColors(starCenter, pTip, pR, uv0, uv0, uv0, coreColor, tipColor, midColor, lockHandle);
                    }
                }
                finally
                {
                    mesh.UnlockEditDataWrite(lockHandle);
                }

                mesh.UpdateBoundingBox();
                mesh.Color = 0xFFFF9A28u;
                return mesh;
            }
            catch
            {
                return null;
            }
        }

        private void SpawnEnhancedWhiteSmoke(Vec3 muzzlePos, Vec3 shotPos, Vec3 forward, Mat3 flashBasis)
        {
            Scene scene = Mission?.Scene;
            if (scene == null)
                return;

            try
            {
                Vec3 cameraPos = scene.LastFinalRenderCameraPosition;
                float distSq = muzzlePos.DistanceSquared(cameraPos);

                if (distSq > MaxVisibleDistanceSq)
                    return;

                // Дальний LOD (95–145м): 1 нативный burst без GameEntity и без нагрузки на OnMissionTick
                if (distSq > MediumDetailDistanceSq)
                {
                    MatrixFrame farFrame = new MatrixFrame(flashBasis, muzzlePos);
                    Mission.AddParticleSystemBurstByName(WhiteSmokeBurstParticle, farFrame, false);
                    Mission.AddParticleSystemBurstByName(MuzzleSparksParticle, farFrame, false);
                    return;
                }

                // Адаптивный залповый режим: при >= 6 облаков в воздухе или на средней дистанции (45–95м)
                // автоматически переходим на облегченный профиль (5 эмиттеров вместо 14, без динамического света и 3D-меша)
                bool volleyMode = _activeClouds.Count >= VolleyThrottleThreshold;
                bool fullDetail = !volleyMode && distSq <= FullDetailDistanceSq;

                // Жесткий лимит активных облаков для защиты FPS при массовом залпе
                while (_activeClouds.Count >= MaxActiveClouds)
                {
                    DisposeCloud(_activeClouds[0]);
                    _activeClouds.RemoveAt(0);
                }

                GameEntity cloudEntity = GameEntity.CreateEmpty(scene, false, false, false);
                if (cloudEntity == null)
                    return;

                MatrixFrame entityFrame = new MatrixFrame(Mat3.Identity, muzzlePos);
                cloudEntity.SetGlobalFrame(in entityFrame, true);

                bool allowLight = fullDetail && distSq <= LightDistanceSq && CountActiveFlashLights() < MaxActiveFlashLights;

                SmokeCloudInstance instance = new SmokeCloudInstance
                {
                    CloudEntity = cloudEntity,
                    Age = 0f,
                    FlashMeshDuration = 0.16f,
                    FlameBrakeTime = 0.065f,
                    FlameEmitDuration = 0.10f,
                    FlameCutoffDuration = 0.22f,
                    SteamEmitDuration = 0.34f,
                    FlashLightDuration = 0.14f,
                    FlashLightPeakIntensity = 260f,
                    HangBrakeTime = 0.24f,
                    MaxLifetime = fullDetail ? 8.5f : 6.0f,
                    FlashMeshHidden = true,
                    FlameBraked = false,
                    FlameStopped = true,
                    FlameHidden = true,
                    SteamStopped = false,
                    FlashLightOff = !allowLight,
                    HangBrakeApplied = false
                };

                // =========================================================================
                // 1. ОПТИМИЗИРОВАННОЕ ДУЛЬНОЕ ПЛАМЯ СТРОГО ПО ОСИ СТВОЛА (vx=0, vy=0)
                //    Снижен overdraw в ~4.5x: 2 blacksmith + 1 invoker (в залпе: 1 invoker)
                // =========================================================================
                if (EnableEnhancedMuzzleFlash)
                {
                    // Слой 1А: Процедурный 3D-факел только на ближней дистанции вне массового залпа
                    if (fullDetail)
                    {
                        Mesh flashMesh = CreateMuzzleFlashMesh();
                        if (flashMesh != null)
                        {
                            GameEntity flashMeshEntity = GameEntity.CreateEmpty(scene, false, false, false);
                            if (flashMeshEntity != null)
                            {
                                Mat3 rolledBasis = flashBasis;
                                rolledBasis.RotateAboutUp((float)(_rng.NextDouble() * Math.PI * 2.0));
                                MatrixFrame baseMeshFrame = new MatrixFrame(rolledBasis, muzzlePos);
                                MatrixFrame startFrame = baseMeshFrame;
                                startFrame.Scale(new Vec3(0.70f, 0.70f, 0.70f));

                                flashMeshEntity.AddMesh(flashMesh, true);
                                flashMeshEntity.SetGlobalFrame(in startFrame, true);

                                instance.FlashMeshEntity = flashMeshEntity;
                                instance.FlashMesh = flashMesh;
                                instance.FlashMeshBaseFrame = baseMeshFrame;
                                instance.FlashMeshHidden = false;
                            }
                        }

                        // Слой 1Б: 2 языка чистого кузнечного пламени (вместо 5 x 8.5x)
                        float[] flameSteps = new float[] { 0.10f, 0.70f };
                        for (int s = 0; s < flameSteps.Length; s++)
                        {
                            MatrixFrame jetFrame = new MatrixFrame(flashBasis, forward * flameSteps[s]);
                            float stepScale = s == 0 ? 2.20f : 1.95f;
                            jetFrame.Scale(new Vec3(stepScale, stepScale, stepScale));
                            ParticleSystem jetPs = ParticleSystem.CreateParticleSystemAttachedToEntity(BlacksmithFlameParticle, cloudEntity, ref jetFrame);
                            if (jetPs != null)
                            {
                                jetPs.SetDontRemoveFromEntity(true);
                                jetPs.SetRuntimeTimeMultiplier(2.8f);
                                jetPs.SetRuntimeEmissionRateMultiplier(4.5f);
                                instance.MuzzleFlames.Add(jetPs);
                                instance.FlameStopped = false;
                                instance.FlameHidden = false;
                            }
                        }
                    }

                    // Слой 1В: 1 плотное симметричное огненное ядро (invoker)
                    MatrixFrame denseFrame = new MatrixFrame(flashBasis, forward * 0.22f);
                    denseFrame.Scale(new Vec3(2.10f, 2.10f, 2.10f));
                    ParticleSystem densePs = ParticleSystem.CreateParticleSystemAttachedToEntity(DenseFlameJetParticle, cloudEntity, ref denseFrame);
                    if (densePs != null)
                    {
                        densePs.SetDontRemoveFromEntity(true);
                        densePs.SetRuntimeTimeMultiplier(2.6f);
                        densePs.SetRuntimeEmissionRateMultiplier(fullDetail ? 2.2f : 1.5f);
                        instance.MuzzleFlames.Add(densePs);
                        instance.FlameStopped = false;
                        instance.FlameHidden = false;
                    }

                    // Слой 1Г: Мгновенные горячие огненные искры
                    Mission.AddParticleSystemBurstByName(FierySparksParticle, new MatrixFrame(flashBasis, muzzlePos), false);
                    if (fullDetail)
                    {
                        Mission.AddParticleSystemBurstByName(MuzzleSparksParticle, new MatrixFrame(flashBasis, muzzlePos + forward * 0.25f), false);
                    }
                }
                else
                {
                    Mission.AddParticleSystemBurstByName(MuzzleSparksParticle, new MatrixFrame(flashBasis, muzzlePos), false);
                }

                // Короткая оранжевая вспышка освещения (строго до 35м, макс. 4 активных огня)
                if (allowLight)
                {
                    Light flashLight = Light.CreatePointLight(9.5f);
                    if (flashLight != null)
                    {
                        flashLight.LightColor = new Vec3(1.0f, 0.58f, 0.18f);
                        flashLight.Intensity = instance.FlashLightPeakIntensity;
                        flashLight.ShadowEnabled = false;
                        flashLight.Frame = new MatrixFrame(Mat3.Identity, forward * 0.15f);
                        cloudEntity.AddLight(flashLight);
                        instance.FlashLight = flashLight;
                    }
                    else
                    {
                        instance.FlashLightOff = true;
                    }
                }

                // 2. ОПТИМИЗИРОВАННОЕ ОБЛАКО БЕЛОГО ДЫМА: 8 psys_smoke вблизи (3 в залпе/на средней дистанции)
                int burstCount = fullDetail ? 8 : 3;
                for (int i = 0; i < burstCount; i++)
                {
                    Vec3 localOffset;
                    if (fullDetail && i == 0)
                    {
                        localOffset = (shotPos - muzzlePos) - forward * 0.08f + new Vec3(0f, 0f, 0.06f);
                    }
                    else
                    {
                        int coneIdx = fullDetail ? (i - 1) : i;
                        int coneTotal = fullDetail ? (burstCount - 1) : burstCount;
                        float t = coneTotal > 1 ? (float)coneIdx / (coneTotal - 1) : 0f;
                        float distAlong = 0.75f + t * 2.65f;
                        float coneSpread = 0.30f + t * 0.75f;
                        localOffset = forward * distAlong + RandomJitter(coneSpread);
                    }

                    MatrixFrame localFrame = new MatrixFrame(Mat3.Identity, localOffset);
                    ParticleSystem ps = ParticleSystem.CreateParticleSystemAttachedToEntity(WhiteSmokeBurstParticle, cloudEntity, ref localFrame);
                    if (ps != null)
                    {
                        ps.SetDontRemoveFromEntity(true);
                        ps.SetRuntimeTimeMultiplier(1.0f);
                        instance.SlowSmokeBursts.Add(ps);
                    }
                }

                // 3. ЯРКО-БЕЛЫЙ ПОДСЛОЙ (3 prt_steam_bath вблизи, 1 в залпе — высветляет облако без overdraw)
                int steamCount = fullDetail ? 3 : 1;
                for (int w = 0; w < steamCount; w++)
                {
                    float wt = steamCount > 1 ? (float)w / (steamCount - 1) : 0.35f;
                    Vec3 steamOffset = forward * (0.85f + wt * 2.15f) + RandomJitter(0.38f);
                    MatrixFrame steamFrame = new MatrixFrame(Mat3.Identity, steamOffset);
                    ParticleSystem steamPs = ParticleSystem.CreateParticleSystemAttachedToEntity(BrightWhiteSteamParticle, cloudEntity, ref steamFrame);
                    if (steamPs != null)
                    {
                        steamPs.SetDontRemoveFromEntity(true);
                        steamPs.SetRuntimeTimeMultiplier(1.0f);
                        steamPs.SetRuntimeEmissionRateMultiplier(fullDetail ? 5.0f : 3.5f);
                        instance.BrightWhiteSteams.Add(steamPs);
                    }
                }

                if (instance.SlowSmokeBursts.Count == 0 && instance.MuzzleFlames.Count == 0)
                {
                    cloudEntity.Remove(0);
                    return;
                }

                _activeClouds.Add(instance);
            }
            catch
            {
                // Не допускаем сбоя клиента при проблемах с нативной сценой или отсутствием эффекта
            }
        }

        public override void OnMissionTick(float dt)
        {
            base.OnMissionTick(dt);

            if (dt <= 0f || Mission == null || Mission.CurrentState != Mission.State.Continuing)
                return;

            if (!GameNetwork.IsClient && _trackedHandCannonShots.Count > 0)
            {
                CleanupExpiredHandCannonShots();
            }

            if (GameNetwork.IsDedicatedServer || _activeClouds.Count == 0)
                return;

            for (int i = _activeClouds.Count - 1; i >= 0; i--)
            {
                SmokeCloudInstance cloud = _activeClouds[i];
                cloud.Age += dt;

                // 0. Анимация и гашение 3D-меша огненного факела (0.00–0.022с рост, 0.022–0.095с затухание и скрытие)
                if (!cloud.FlashMeshHidden && IsEntityValid(cloud.FlashMeshEntity))
                {
                    if (cloud.Age >= cloud.FlashMeshDuration)
                    {
                        cloud.FlashMeshHidden = true;
                        cloud.FlashMeshEntity.SetVisibilityExcludeParents(false);
                    }
                    else
                    {
                        float t = cloud.Age / cloud.FlashMeshDuration;
                        float scale = t < 0.23f
                            ? 0.45f + (t / 0.23f) * 0.70f
                            : 1.15f - ((t - 0.23f) / 0.77f) * 0.60f;
                        MatrixFrame animFrame = cloud.FlashMeshBaseFrame;
                        animFrame.Scale(new Vec3(scale, scale, scale));
                        cloud.FlashMeshEntity.SetGlobalFrame(in animFrame, true);

                        if (cloud.FlashMesh != null)
                        {
                            float alphaFade = t < 0.30f ? 1.0f : (1.0f - (t - 0.30f) / 0.70f);
                            uint alphaByte = (uint)Math.Max(0, Math.Min(255, (int)(255f * alphaFade * alphaFade)));
                            cloud.FlashMesh.SetColorAlpha(alphaByte);
                        }
                    }
                }

                // 1. Торможение времени огня с 0.065с (гасит снос пламени ветром вбок) + отсечка эмиссии и гашение
                if (!cloud.FlameBraked && cloud.Age >= cloud.FlameBrakeTime)
                {
                    cloud.FlameBraked = true;
                    for (int f = 0; f < cloud.MuzzleFlames.Count; f++)
                    {
                        cloud.MuzzleFlames[f]?.SetRuntimeTimeMultiplier(0.45f);
                    }
                }

                if (!cloud.FlameStopped && cloud.Age >= cloud.FlameEmitDuration)
                {
                    cloud.FlameStopped = true;
                    for (int f = 0; f < cloud.MuzzleFlames.Count; f++)
                    {
                        cloud.MuzzleFlames[f]?.SetRuntimeEmissionRateMultiplier(0f);
                    }
                }

                if (!cloud.FlameHidden && cloud.Age >= cloud.FlameCutoffDuration)
                {
                    cloud.FlameHidden = true;
                    for (int f = 0; f < cloud.MuzzleFlames.Count; f++)
                    {
                        cloud.MuzzleFlames[f]?.SetEnable(false);
                    }
                }

                // 2. Плавное затухание и выключение оранжевой вспышки света (~0.095с)
                if (!cloud.FlashLightOff && cloud.FlashLight != null)
                {
                    if (cloud.Age >= cloud.FlashLightDuration)
                    {
                        cloud.FlashLightOff = true;
                        cloud.FlashLight.Intensity = 0f;
                        cloud.FlashLight.SetVisibility(false);
                    }
                    else
                    {
                        float lt = 1.0f - (cloud.Age / cloud.FlashLightDuration);
                        cloud.FlashLight.Intensity = cloud.FlashLightPeakIntensity * lt * lt;
                    }
                }

                // 3. Отсечка и замедление ярко-белого подслоя prt_steam_bath (к 0.38с)
                if (!cloud.SteamStopped && cloud.Age >= cloud.SteamEmitDuration)
                {
                    cloud.SteamStopped = true;
                    for (int w = 0; w < cloud.BrightWhiteSteams.Count; w++)
                    {
                        ParticleSystem steamPs = cloud.BrightWhiteSteams[w];
                        if (steamPs != null)
                        {
                            steamPs.SetRuntimeEmissionRateMultiplier(0f);
                            steamPs.SetRuntimeTimeMultiplier(0.35f);
                        }
                    }
                }

                // 4. Аэродинамическое «зависание» на 0.24с: сильное торможение (~10x),
                //    чтобы дым почти не уносило ветром в сторону
                if (!cloud.HangBrakeApplied && cloud.Age >= cloud.HangBrakeTime)
                {
                    cloud.HangBrakeApplied = true;
                    for (int s = 0; s < cloud.SlowSmokeBursts.Count; s++)
                    {
                        ParticleSystem ps = cloud.SlowSmokeBursts[s];
                        if (ps != null)
                        {
                            ps.SetRuntimeTimeMultiplier(0.08f + (float)_rng.NextDouble() * 0.03f);
                        }
                    }
                }

                // 5. Удаление строго по таймеру (0 нативных вызовов HasAliveParticles каждый кадр!)
                if (cloud.Age >= cloud.MaxLifetime)
                {
                    DisposeCloud(cloud);
                    _activeClouds.RemoveAt(i);
                }
            }
        }

        private static bool IsEntityValid(GameEntity entity)
        {
            return entity != null && entity.Pointer != UIntPtr.Zero && entity.Scene != null;
        }

        private void DisposeCloud(SmokeCloudInstance cloud)
        {
            if (cloud == null || Mission == null || Mission.CurrentState != Mission.State.Continuing)
                return;

            try
            {
                if (IsEntityValid(cloud.FlashMeshEntity))
                {
                    cloud.FlashMeshEntity.Remove(0);
                }
            }
            catch { }

            try
            {
                if (IsEntityValid(cloud.CloudEntity))
                {
                    cloud.CloudEntity.Remove(0);
                }
            }
            catch { }
        }

        private void ResetSmokeStateOnly()
        {
            // При OnClearScene / OnEndMission / OnRemoveBehavior нативная сцена уже очищается движком;
            // вызов Remove(0) в этот момент опасен (риск 0xC0000005), поэтому очищаем только управляемый список и кэш.
            _activeClouds.Clear();
            _trackedHandCannonShots.Clear();
            _expiredShotIds.Clear();
            _pendingBlows.Clear();
            _isRegisteringSyntheticBlow = false;
            _cachedFlashMaterial = null;
        }

        public override void OnClearScene()
        {
            base.OnClearScene();
            ResetSmokeStateOnly();
        }

        protected override void OnEndMission()
        {
            ResetSmokeStateOnly();
            base.OnEndMission();
        }

        public override void OnRemoveBehavior()
        {
            ResetSmokeStateOnly();
            base.OnRemoveBehavior();
        }
    }
}
