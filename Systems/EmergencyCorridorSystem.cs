using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Pathfind;
using Game.Serialization;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using NetCarLane = Game.Net.CarLane;
using NetCarLaneFlags = Game.Net.CarLaneFlags;
using NetCurve = Game.Net.Curve;
using NetEdge = Game.Net.Edge;
using ObjectTransform = Game.Objects.Transform;
using VehicleAmbulance = Game.Vehicles.Ambulance;
using VehicleCar = Game.Vehicles.Car;
using VehicleCarCurrentLane = Game.Vehicles.CarCurrentLane;
using VehicleCarFlags = Game.Vehicles.CarFlags;
using VehicleFireEngine = Game.Vehicles.FireEngine;
using VehiclePoliceCar = Game.Vehicles.PoliceCar;

namespace RoadConstructionEvents
{
    public partial class EmergencyCorridorSystem : GameSystemBase, IPreSerialize
    {
        private static readonly bool s_DisabledForStability = true;
        private EntityQuery m_EmergencyVehicleQuery;
        private readonly Dictionary<Entity, LaneBlockSnapshot> m_OriginalLaneBlocks = new Dictionary<Entity, LaneBlockSnapshot>(16);
        private readonly Dictionary<Entity, float2> m_DesiredLaneBlocks = new Dictionary<Entity, float2>(16);
        private readonly List<Entity> m_ScratchLanes = new List<Entity>(16);
        private float m_NextRefreshTime;

        protected override void OnCreate()
        {
            base.OnCreate();

            m_EmergencyVehicleQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<VehicleCar>(),
                    ComponentType.ReadOnly<VehicleCarCurrentLane>(),
                    ComponentType.ReadOnly<ObjectTransform>()
                },
                Any = new[]
                {
                    ComponentType.ReadOnly<VehicleAmbulance>(),
                    ComponentType.ReadOnly<VehicleFireEngine>(),
                    ComponentType.ReadOnly<VehiclePoliceCar>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>()
                }
            });
        }

        protected override void OnUpdate()
        {
            if (s_DisabledForStability)
            {
                RestoreAllLaneBlocks();
                return;
            }

            Setting setting = Mod.m_Setting;
            if (setting == null || !setting.Enabled || !setting.EmergencyCorridorEnabled)
            {
                RestoreAllLaneBlocks();
                return;
            }

            float now = UnityEngine.Time.time;
            if (now < m_NextRefreshTime)
                return;

            m_NextRefreshTime = now + 0.18f;
            RefreshMovingEmergencyBlocks(setting);
        }

        protected override void OnDestroy()
        {
            RestoreAllLaneBlocks();
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            RestoreAllLaneBlocks();
            base.OnGamePreload(purpose, mode);
        }

        public void PreSerialize(Context context)
        {
            RestoreAllLaneBlocks();
        }

        private void RefreshMovingEmergencyBlocks(Setting setting)
        {
            m_DesiredLaneBlocks.Clear();

            if (!m_EmergencyVehicleQuery.IsEmptyIgnoreFilter)
            {
                NativeArray<Entity> vehicles = m_EmergencyVehicleQuery.ToEntityArray(Allocator.Temp);
                try
                {
                    for (int i = 0; i < vehicles.Length; i++)
                    {
                        Entity vehicle = vehicles[i];
                        if (!EntityManager.Exists(vehicle) ||
                            !EntityManager.HasComponent<VehicleCar>(vehicle) ||
                            !EntityManager.HasComponent<VehicleCarCurrentLane>(vehicle))
                        {
                            continue;
                        }

                        VehicleCar car = EntityManager.GetComponentData<VehicleCar>(vehicle);
                        if ((car.m_Flags & VehicleCarFlags.Emergency) == 0)
                            continue;

                        VehicleCarCurrentLane currentLane = EntityManager.GetComponentData<VehicleCarCurrentLane>(vehicle);
                        if (!TryBuildEmergencyBlock(currentLane, setting, out Entity lane, out float2 range))
                            continue;

                        if (m_DesiredLaneBlocks.TryGetValue(lane, out float2 existing))
                            m_DesiredLaneBlocks[lane] = new float2(math.min(existing.x, range.x), math.max(existing.y, range.y));
                        else
                            m_DesiredLaneBlocks.Add(lane, range);
                    }
                }
                finally
                {
                    if (vehicles.IsCreated)
                        vehicles.Dispose();
                }
            }

            ApplyDesiredLaneBlocks();
            RestoreUnusedLaneBlocks();
        }

        private bool TryBuildEmergencyBlock(VehicleCarCurrentLane currentLane, Setting setting, out Entity lane, out float2 range)
        {
            lane = Entity.Null;
            range = default;

            if (currentLane.m_Lane == Entity.Null ||
                !EntityManager.Exists(currentLane.m_Lane) ||
                !EntityManager.HasComponent<NetCarLane>(currentLane.m_Lane) ||
                !EntityManager.HasComponent<NetCurve>(currentLane.m_Lane))
            {
                return false;
            }

            NetCurve curve = EntityManager.GetComponentData<NetCurve>(currentLane.m_Lane);
            if (curve.m_Length <= 1f)
                return false;

            float currentT = math.saturate(currentLane.m_CurvePosition.x);
            float direction = math.select(1f, -1f, currentLane.m_CurvePosition.z < currentLane.m_CurvePosition.x);
            float startMeters = 4f;
            float endMeters = math.clamp(setting.EmergencyCorridorRadiusMeters, 24f, 140f);
            float startT = currentT + direction * (startMeters / curve.m_Length);
            float endT = currentT + direction * (endMeters / curve.m_Length);
            float minT = math.saturate(math.min(startT, endT));
            float maxT = math.saturate(math.max(startT, endT));

            if (maxT - minT < 0.015f)
                return false;

            lane = currentLane.m_Lane;
            range = new float2(minT, maxT);
            return true;
        }

        private void ApplyDesiredLaneBlocks()
        {
            foreach (KeyValuePair<Entity, float2> pair in m_DesiredLaneBlocks)
            {
                Entity lane = pair.Key;
                if (!EntityManager.Exists(lane) || !EntityManager.HasComponent<NetCarLane>(lane))
                    continue;

                NetCarLane current = EntityManager.GetComponentData<NetCarLane>(lane);
                if (!m_OriginalLaneBlocks.TryGetValue(lane, out LaneBlockSnapshot snapshot))
                {
                    if (HasExistingNonEmergencyBlock(current))
                        continue;

                    snapshot = new LaneBlockSnapshot(current);
                    m_OriginalLaneBlocks.Add(lane, snapshot);
                }

                NetCarLane updated = snapshot.OriginalLane;
                updated.m_BlockageStart = ToBlockByte(pair.Value.x);
                updated.m_BlockageEnd = ToBlockByte(pair.Value.y);
                updated.m_CautionStart = updated.m_BlockageStart;
                updated.m_CautionEnd = updated.m_BlockageEnd;

                if (!LaneEmergencyBlockEquals(current, updated))
                {
                    EntityManager.SetComponentData(lane, updated);
                    MarkLaneAndOwnerPathfindUpdated(lane);
                }
            }
        }

        private void RestoreUnusedLaneBlocks()
        {
            if (m_OriginalLaneBlocks.Count == 0)
                return;

            m_ScratchLanes.Clear();
            foreach (KeyValuePair<Entity, LaneBlockSnapshot> pair in m_OriginalLaneBlocks)
            {
                if (!m_DesiredLaneBlocks.ContainsKey(pair.Key))
                    m_ScratchLanes.Add(pair.Key);
            }

            for (int i = 0; i < m_ScratchLanes.Count; i++)
            {
                Entity lane = m_ScratchLanes[i];
                RestoreLaneBlock(lane);
                m_OriginalLaneBlocks.Remove(lane);
            }
        }

        private void RestoreAllLaneBlocks()
        {
            if (m_OriginalLaneBlocks.Count == 0)
                return;

            m_ScratchLanes.Clear();
            foreach (KeyValuePair<Entity, LaneBlockSnapshot> pair in m_OriginalLaneBlocks)
                m_ScratchLanes.Add(pair.Key);

            for (int i = 0; i < m_ScratchLanes.Count; i++)
                RestoreLaneBlock(m_ScratchLanes[i]);

            m_OriginalLaneBlocks.Clear();
            m_DesiredLaneBlocks.Clear();
        }

        private void RestoreLaneBlock(Entity lane)
        {
            if (!m_OriginalLaneBlocks.TryGetValue(lane, out LaneBlockSnapshot snapshot))
                return;

            if (!EntityManager.Exists(lane) || !EntityManager.HasComponent<NetCarLane>(lane))
                return;

            EntityManager.SetComponentData(lane, snapshot.OriginalLane);
            MarkLaneAndOwnerPathfindUpdated(lane);
        }

        private static bool HasExistingNonEmergencyBlock(NetCarLane lane)
        {
            return lane.m_BlockageEnd >= lane.m_BlockageStart ||
                   (lane.m_Flags & NetCarLaneFlags.Forbidden) != 0;
        }

        private static bool LaneEmergencyBlockEquals(NetCarLane current, NetCarLane updated)
        {
            return current.m_BlockageStart == updated.m_BlockageStart &&
                   current.m_BlockageEnd == updated.m_BlockageEnd &&
                   current.m_CautionStart == updated.m_CautionStart &&
                   current.m_CautionEnd == updated.m_CautionEnd &&
                   current.m_SpeedLimit == updated.m_SpeedLimit &&
                   current.m_Flags == updated.m_Flags &&
                   current.m_AccessRestriction == updated.m_AccessRestriction;
        }

        private static byte ToBlockByte(float value)
        {
            return (byte)math.clamp((int)math.round(math.saturate(value) * 255f), 0, 255);
        }

        private void MarkLaneAndOwnerPathfindUpdated(Entity lane)
        {
            MarkPathfindUpdated(lane);
            if (lane == Entity.Null || !EntityManager.Exists(lane) || !EntityManager.HasComponent<Owner>(lane))
                return;

            Entity owner = EntityManager.GetComponentData<Owner>(lane).m_Owner;
            if (owner == Entity.Null || !EntityManager.Exists(owner))
                return;

            MarkPathfindUpdated(owner);
            if (!EntityManager.HasComponent<NetEdge>(owner))
                return;

            NetEdge edge = EntityManager.GetComponentData<NetEdge>(owner);
            MarkPathfindUpdated(edge.m_Start);
            MarkPathfindUpdated(edge.m_End);
        }

        private void MarkPathfindUpdated(Entity entity)
        {
            if (!EntityManager.Exists(entity))
                return;

            if (!EntityManager.HasComponent<PathfindUpdated>(entity))
                EntityManager.AddComponent<PathfindUpdated>(entity);

            if (!EntityManager.HasComponent<Updated>(entity))
                EntityManager.AddComponent<Updated>(entity);
        }

        private readonly struct LaneBlockSnapshot
        {
            public readonly NetCarLane OriginalLane;

            public LaneBlockSnapshot(NetCarLane originalLane)
            {
                OriginalLane = originalLane;
            }
        }
    }
}
