using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Events;
using Game.Net;
using Game.Notifications;
using Game.Pathfind;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Serialization;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using BuildingMaintenanceDepot = Game.Buildings.MaintenanceDepot;
using BuildingPoliceStation = Game.Buildings.PoliceStation;
using GameEvent = Game.Common.Event;
using NetCarLane = Game.Net.CarLane;
using NetConnectionLane = Game.Net.ConnectionLane;
using NetCurve = Game.Net.Curve;
using NetEdge = Game.Net.Edge;
using NetLaneConnection = Game.Net.LaneConnection;
using NetOutsideConnection = Game.Net.OutsideConnection;
using NetParkingLane = Game.Net.ParkingLane;
using NetSubLane = Game.Net.SubLane;
using ObjectStopped = Game.Objects.Stopped;
using ObjectTransform = Game.Objects.Transform;
using Vehicle = Game.Vehicles.Vehicle;
using VehicleAmbulance = Game.Vehicles.Ambulance;
using VehicleCar = Game.Vehicles.Car;
using VehicleCarCurrentLane = Game.Vehicles.CarCurrentLane;
using VehicleCarFlags = Game.Vehicles.CarFlags;
using VehicleCarLaneFlags = Game.Vehicles.CarLaneFlags;
using VehicleCarNavigation = Game.Vehicles.CarNavigation;
using VehicleFireEngine = Game.Vehicles.FireEngine;
using VehicleMaintenanceVehicle = Game.Vehicles.MaintenanceVehicle;
using VehicleMaintenanceVehicleFlags = Game.Vehicles.MaintenanceVehicleFlags;
using VehiclePoliceCar = Game.Vehicles.PoliceCar;
using VehiclePoliceCarFlags = Game.Vehicles.PoliceCarFlags;

namespace RoadConstructionEvents
{
    public struct ConstructionLaneBlocker : IComponentData
    {
        public Entity Lane;
        public float2 CurvePosition;
    }

    public partial class RoadConstructionSystem : GameSystemBase, IPreSerialize
    {
        private EntityQuery m_RoadQuery;
        private EntityQuery m_CarLaneQuery;
        private EntityQuery m_ConnectionLaneQuery;
        private EntityQuery m_ConstructionLaneBlockerQuery;
        private EntityQuery m_MaintenanceDepotQuery;
        private EntityQuery m_PoliceStationQuery;
        private EntityQuery m_ServiceVehicleQuery;
        private EntityQuery m_EmergencyVehicleQuery;
        private EntityQuery m_CorridorVehicleQuery;
        private EntityQuery m_TrafficConfigurationQuery;
        private EntityQuery m_StaticObjectPrefabQuery;
        private EntityQuery m_TrafficSignalPrefabQuery;
        private IconCommandSystem m_IconCommandSystem;
        private PrefabSystem m_PrefabSystem;
        private SimulationSystem m_SimulationSystem;

        private const int kMaxSafeActiveClosures = 8;
        private const int kMaxActivePoliceSupportRequests = 4;
        private const float kPoliceSupportRetryDelaySeconds = 20f;
        private const float kAlternatingEntryGateLength = 0.18f;
        private const float kAlternatingEntryGateVisualT = 0.08f;

        private readonly List<ConstructionClosure> m_Closures = new List<ConstructionClosure>(32);
        private readonly Dictionary<Entity, float> m_ReopenCooldowns = new Dictionary<Entity, float>();
        private readonly List<Entity> m_BarrierPrefabs = new List<Entity>(16);
        private readonly List<Entity> m_ConePrefabs = new List<Entity>(16);
        private readonly List<Entity> m_SignPrefabs = new List<Entity>(16);
        private readonly List<Entity> m_EquipmentPrefabs = new List<Entity>(16);
        private readonly List<Entity> m_TrafficSignalPrefabs = new List<Entity>(16);
        private readonly List<EmergencyVehicleSnapshot> m_EmergencyVehicles = new List<EmergencyVehicleSnapshot>(16);

        private Unity.Mathematics.Random m_Random;
        private uint m_CurrentSeed;
        private float m_NextStartTime;
        private float m_NextEmergencyCorridorScanTime;
        private bool m_PropPrefabsResolved;
        private bool m_LoggedMissingPropPrefabs;
        private Material m_OrangeMaterial;
        private Material m_WhiteMaterial;
        private Material m_RedMaterial;
        private Material m_YellowMaterial;
        private Material m_AmberMaterial;
        private Material m_DarkMaterial;
        private Material m_RubberMaterial;
        private Material m_AsphaltMaterial;
        private Material m_BlueMaterial;
        private Material m_GreenMaterial;
        private Mesh m_ConeMesh;
        private bool m_StartupCleanupDone;

        private static readonly string[] s_BarrierTerms =
        {
            "barricade",
            "barrier",
            "roadblock",
            "road block",
            "blockade",
            "construction fence",
            "temporary fence",
            "traffic separator"
        };

        private static readonly string[] s_ConeTerms =
        {
            "traffic cone",
            "cone",
            "pylon",
            "bollard"
        };

        private static readonly string[] s_SignTerms =
        {
            "road work",
            "roadwork",
            "construction sign",
            "warning sign",
            "work sign",
            "works sign",
            "detour"
        };

        private static readonly string[] s_EquipmentTerms =
        {
            "excavator",
            "bulldozer",
            "backhoe",
            "loader",
            "road roller",
            "steamroller",
            "construction vehicle",
            "construction truck",
            "maintenance truck",
            "maintenance vehicle"
        };

        private static readonly string[] s_TrafficSignalTerms =
        {
            "traffic light",
            "traffic signal",
            "signal light",
            "stop light",
            "stoplight"
        };

        protected override void OnCreate()
        {
            base.OnCreate();
            m_IconCommandSystem = World.GetOrCreateSystemManaged<IconCommandSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();

            m_RoadQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<NetEdge>(),
                    ComponentType.ReadOnly<Road>(),
                    ComponentType.ReadOnly<NetCurve>(),
                    ComponentType.ReadOnly<NetSubLane>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>()
                }
            });

            m_StaticObjectPrefabQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<PrefabData>(),
                    ComponentType.ReadOnly<ObjectData>(),
                    ComponentType.ReadOnly<StaticObjectData>(),
                    ComponentType.ReadOnly<ObjectGeometryData>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<BuildingData>(),
                    ComponentType.ReadOnly<VehicleData>()
                }
            });

            m_TrafficSignalPrefabQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<PrefabData>(),
                    ComponentType.ReadOnly<ObjectData>(),
                    ComponentType.ReadOnly<TrafficLightData>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<BuildingData>(),
                    ComponentType.ReadOnly<VehicleData>()
                }
            });

            m_CarLaneQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<NetCarLane>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>()
                }
            });

            m_ConnectionLaneQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<NetConnectionLane>(),
                    ComponentType.ReadOnly<NetLaneConnection>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>()
                }
            });

            m_ConstructionLaneBlockerQuery = GetEntityQuery(ComponentType.ReadOnly<ConstructionLaneBlocker>());

            m_ServiceVehicleQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Vehicle>(),
                    ComponentType.ReadOnly<ServiceDispatch>(),
                    ComponentType.ReadOnly<ObjectTransform>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>()
                }
            });

            m_EmergencyVehicleQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Vehicle>(),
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

            m_CorridorVehicleQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[]
                {
                    ComponentType.ReadOnly<Vehicle>(),
                    ComponentType.ReadOnly<VehicleCar>(),
                    ComponentType.ReadWrite<VehicleCarCurrentLane>(),
                    ComponentType.ReadWrite<VehicleCarNavigation>(),
                    ComponentType.ReadOnly<ObjectTransform>()
                },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>()
                }
            });

            m_MaintenanceDepotQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<BuildingMaintenanceDepot>() },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>()
                }
            });

            m_PoliceStationQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<BuildingPoliceStation>() },
                None = new[]
                {
                    ComponentType.ReadOnly<Deleted>(),
                    ComponentType.ReadOnly<Temp>()
                }
            });

            m_TrafficConfigurationQuery = GetEntityQuery(ComponentType.ReadOnly<TrafficConfigurationData>());
            SetRandomSeed(92731u);
        }

        protected override void OnUpdate()
        {
            Setting setting = Mod.m_Setting;
            if (setting == null || !setting.Enabled)
            {
                if (setting == null || setting.RestoreWhenDisabled)
                    RestoreAllClosures(UnityEngine.Time.time);
                if (setting != null)
                    RunStartupCleanup(setting, UnityEngine.Time.time);
                return;
            }

            EnsureRandomSeed(setting);

            float now = UnityEngine.Time.time;
            RunStartupCleanup(setting, now);
            RestoreExpiredClosures(now);
            TrimToTargetClosureCount(setting, now);
            RefreshActiveClosures(setting, now);
            TryStartNextClosure(setting, now);
        }

        protected override void OnDestroy()
        {
            RestoreAllClosures(UnityEngine.Time.time);
            DestroyRuntimeVisualAssets();
            base.OnDestroy();
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            m_StartupCleanupDone = false;
            RestoreAllClosures(UnityEngine.Time.time);
            DestroyRuntimeVisualAssets();
            base.OnGamePreload(purpose, mode);
        }

        public void PreSerialize(Context context)
        {
            bool hadClosures = m_Closures.Count != 0;
            RestoreSerializableClosureStateForSave();
            int cleaned = CleanupOrphanedConstructionData(false);
            if (hadClosures || cleaned != 0)
                Mod.log.Info($"Road construction lane data restored before save without ending active work zones. Cleaned {cleaned} leftover item(s).");
        }

        private void RestoreSerializableClosureStateForSave()
        {
            for (int i = 0; i < m_Closures.Count; i++)
            {
                ConstructionClosure closure = m_Closures[i];
                RemoveSupportVehicles(closure);
                RemoveIcon(closure);
                RemovePhysicalLaneBlockers(closure);
                RestoreTemporaryLaneSignals(closure);

                for (int j = 0; j < closure.Lanes.Count; j++)
                {
                    LaneSnapshot snapshot = closure.Lanes[j];
                    if (!EntityManager.Exists(snapshot.Lane) || !EntityManager.HasComponent<NetCarLane>(snapshot.Lane))
                        continue;

                    EntityManager.SetComponentData(snapshot.Lane, snapshot.OriginalLane);
                    MarkLaneAndOwnerPathfindUpdated(snapshot.Lane);
                }

                RestoreConnectionLanes(closure);
            }
        }

        private void RunStartupCleanup(Setting setting, float now)
        {
            if (m_StartupCleanupDone)
                return;

            m_StartupCleanupDone = true;
            if (!setting.CleanupOrphanedClosuresOnLoad)
            {
                CleanupOrphanedLaneBlockers();
                return;
            }

            int cleaned = CleanupOrphanedConstructionData(true);
            int iconTargets = CleanupOrphanedClosureIcons();
            if (iconTargets != 0)
                Mod.log.Info($"Road construction startup cleanup requested stale warning icon removal on {iconTargets} road segment(s).");
            if (cleaned != 0)
                m_NextStartTime = math.max(m_NextStartTime, now + math.max(10f, setting.TimeBetweenStartsSeconds));
        }

        private int CleanupOrphanedConstructionData(bool logWhenClean)
        {
            int cleaned = CleanupOrphanedLaneBlockers();
            cleaned += CleanupOrphanedCarLanes();
            cleaned += CleanupOrphanedConnectionLanes();

            if (cleaned != 0 && logWhenClean)
                Mod.log.Info($"Road construction startup cleanup repaired {cleaned} leftover lane closure item(s).");

            return cleaned;
        }

        private int CleanupOrphanedClosureIcons()
        {
            if (m_IconCommandSystem == null || m_TrafficConfigurationQuery.IsEmptyIgnoreFilter || m_RoadQuery.IsEmptyIgnoreFilter)
                return 0;

            TrafficConfigurationData data = m_TrafficConfigurationQuery.GetSingleton<TrafficConfigurationData>();
            Entity roadConnectionIcon = data.m_RoadConnectionNotification;
            Entity bottleneckIcon = data.m_BottleneckNotification;
            Entity deadEndIcon = data.m_DeadEndNotification;
            if (roadConnectionIcon == Entity.Null && bottleneckIcon == Entity.Null && deadEndIcon == Entity.Null)
                return 0;

            int targets = 0;
            IconCommandBuffer commandBuffer = m_IconCommandSystem.CreateCommandBuffer();
            NativeArray<Entity> roads = m_RoadQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < roads.Length; i++)
                {
                    Entity road = roads[i];
                    if (!EntityManager.Exists(road))
                        continue;

                    if (roadConnectionIcon != Entity.Null)
                        commandBuffer.Remove(road, roadConnectionIcon, Entity.Null, 0);
                    if (bottleneckIcon != Entity.Null && bottleneckIcon != roadConnectionIcon)
                        commandBuffer.Remove(road, bottleneckIcon, Entity.Null, 0);
                    if (deadEndIcon != Entity.Null && deadEndIcon != roadConnectionIcon && deadEndIcon != bottleneckIcon)
                        commandBuffer.Remove(road, deadEndIcon, Entity.Null, 0);

                    targets++;
                }
            }
            finally
            {
                if (roads.IsCreated)
                    roads.Dispose();
            }

            return targets;
        }

        private int CleanupOrphanedLaneBlockers()
        {
            if (m_ConstructionLaneBlockerQuery.IsEmptyIgnoreFilter)
                return 0;

            int cleaned = 0;
            NativeArray<Entity> blockers = m_ConstructionLaneBlockerQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < blockers.Length; i++)
                {
                    Entity blocker = blockers[i];
                    if (!EntityManager.Exists(blocker))
                        continue;

                    if (EntityManager.HasComponent<ConstructionLaneBlocker>(blocker))
                    {
                        ConstructionLaneBlocker data = EntityManager.GetComponentData<ConstructionLaneBlocker>(blocker);
                        RemoveLaneObject(data.Lane, blocker);
                    }

                    EntityManager.DestroyEntity(blocker);
                    cleaned++;
                }
            }
            finally
            {
                if (blockers.IsCreated)
                    blockers.Dispose();
            }

            return cleaned;
        }

        private int CleanupOrphanedCarLanes()
        {
            if (m_CarLaneQuery.IsEmptyIgnoreFilter)
                return 0;

            int cleaned = 0;
            NativeArray<Entity> lanes = m_CarLaneQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < lanes.Length; i++)
                {
                    Entity laneEntity = lanes[i];
                    if (!EntityManager.Exists(laneEntity) || !EntityManager.HasComponent<NetCarLane>(laneEntity))
                        continue;

                    NetCarLane lane = EntityManager.GetComponentData<NetCarLane>(laneEntity);
                    if (!LooksLikeOrphanedConstructionLane(lane, laneEntity))
                        continue;

                    lane.m_AccessRestriction = Entity.Null;
                    lane.m_Flags &= ~(CarLaneFlags.Forbidden | CarLaneFlags.ForbidPassing | CarLaneFlags.Unsafe | CarLaneFlags.Stop);
                    lane.m_Flags |= CarLaneFlags.AllowEnter;
                    lane.m_BlockageStart = byte.MaxValue;
                    lane.m_BlockageEnd = 0;
                    lane.m_CautionStart = byte.MaxValue;
                    lane.m_CautionEnd = 0;
                    if (lane.m_DefaultSpeedLimit > 0.01f && lane.m_SpeedLimit < lane.m_DefaultSpeedLimit)
                        lane.m_SpeedLimit = lane.m_DefaultSpeedLimit;

                    EntityManager.SetComponentData(laneEntity, lane);
                    MarkLaneAndOwnerPathfindUpdated(laneEntity);
                    cleaned++;
                }
            }
            finally
            {
                if (lanes.IsCreated)
                    lanes.Dispose();
            }

            return cleaned;
        }

        private int CleanupOrphanedConnectionLanes()
        {
            if (m_ConnectionLaneQuery.IsEmptyIgnoreFilter)
                return 0;

            int cleaned = 0;
            NativeArray<Entity> lanes = m_ConnectionLaneQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < lanes.Length; i++)
                {
                    Entity laneEntity = lanes[i];
                    if (!EntityManager.Exists(laneEntity) || !EntityManager.HasComponent<NetConnectionLane>(laneEntity))
                        continue;

                    NetConnectionLane lane = EntityManager.GetComponentData<NetConnectionLane>(laneEntity);
                    if (!LooksLikeOrphanedConstructionConnection(lane, laneEntity))
                        continue;

                    lane.m_AccessRestriction = Entity.Null;
                    lane.m_Flags &= ~ConnectionLaneFlags.Disabled;
                    lane.m_Flags |= ConnectionLaneFlags.AllowEnter | ConnectionLaneFlags.AllowExit | ConnectionLaneFlags.NoRestriction;
                    if (lane.m_RoadTypes == RoadTypes.None)
                        lane.m_RoadTypes = RoadTypes.Car;

                    EntityManager.SetComponentData(laneEntity, lane);
                    MarkLaneAndOwnerPathfindUpdated(laneEntity);
                    cleaned++;
                }
            }
            finally
            {
                if (lanes.IsCreated)
                    lanes.Dispose();
            }

            return cleaned;
        }

        private static bool LooksLikeOrphanedConstructionLane(NetCarLane lane, Entity laneEntity)
        {
            bool selfRestricted = lane.m_AccessRestriction == laneEntity;
            bool fullBlockage = lane.m_BlockageStart == 0 && lane.m_BlockageEnd == byte.MaxValue;
            bool constructionFlags = (lane.m_Flags & (CarLaneFlags.ForbidPassing | CarLaneFlags.Unsafe | CarLaneFlags.Stop)) != 0;
            bool noEnter = (lane.m_Flags & CarLaneFlags.AllowEnter) == 0;
            bool forcedDetour = (lane.m_Flags & CarLaneFlags.Forbidden) != 0;
            return selfRestricted && (fullBlockage || constructionFlags) && (noEnter || forcedDetour);
        }

        private static bool LooksLikeOrphanedConstructionConnection(NetConnectionLane lane, Entity laneEntity)
        {
            return lane.m_AccessRestriction == laneEntity &&
                   (lane.m_Flags & ConnectionLaneFlags.Disabled) != 0 &&
                   lane.m_RoadTypes == RoadTypes.None;
        }

        private void RefreshEmergencyCorridors(Setting setting, float now)
        {
            if (!setting.EmergencyCorridorEnabled || m_EmergencyVehicleQuery.IsEmptyIgnoreFilter)
                return;

            if (now < m_NextEmergencyCorridorScanTime)
                return;

            m_NextEmergencyCorridorScanTime = now + 0.25f;
            m_EmergencyVehicles.Clear();

            NativeArray<Entity> emergencyVehicles = m_EmergencyVehicleQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < emergencyVehicles.Length; i++)
                {
                    Entity vehicle = emergencyVehicles[i];
                    if (!EntityManager.Exists(vehicle) ||
                        !EntityManager.HasComponent<VehicleCar>(vehicle) ||
                        !EntityManager.HasComponent<VehicleCarCurrentLane>(vehicle) ||
                        !EntityManager.HasComponent<ObjectTransform>(vehicle))
                    {
                        continue;
                    }

                    VehicleCar car = EntityManager.GetComponentData<VehicleCar>(vehicle);
                    if ((car.m_Flags & VehicleCarFlags.Emergency) == 0)
                        continue;

                    VehicleCarCurrentLane currentLane = EntityManager.GetComponentData<VehicleCarCurrentLane>(vehicle);
                    Entity roadOwner;
                    if (!TryGetLaneOwner(currentLane.m_Lane, out roadOwner))
                        continue;

                    float3 position = EntityManager.GetComponentData<ObjectTransform>(vehicle).m_Position;
                    m_EmergencyVehicles.Add(new EmergencyVehicleSnapshot(vehicle, roadOwner, position));
                }
            }
            finally
            {
                if (emergencyVehicles.IsCreated)
                    emergencyVehicles.Dispose();
            }

            if (m_EmergencyVehicles.Count == 0 || m_CorridorVehicleQuery.IsEmptyIgnoreFilter)
                return;

            float radius = math.clamp(setting.EmergencyCorridorRadiusMeters, 10f, 180f);
            float radiusSq = radius * radius;
            float sideNudge = math.clamp(setting.EmergencyCorridorSideNudge, 0f, 0.5f);
            float yieldSpeed = math.max(0f, setting.EmergencyCorridorYieldSpeedKmh / 3.6f);

            NativeArray<Entity> vehicles = m_CorridorVehicleQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < vehicles.Length; i++)
                {
                    Entity vehicle = vehicles[i];
                    if (!EntityManager.Exists(vehicle) ||
                        !EntityManager.HasComponent<VehicleCar>(vehicle) ||
                        !EntityManager.HasComponent<VehicleCarCurrentLane>(vehicle) ||
                        !EntityManager.HasComponent<ObjectTransform>(vehicle))
                    {
                        continue;
                    }

                    VehicleCar car = EntityManager.GetComponentData<VehicleCar>(vehicle);
                    if ((car.m_Flags & VehicleCarFlags.Emergency) != 0)
                        continue;

                    VehicleCarCurrentLane currentLane = EntityManager.GetComponentData<VehicleCarCurrentLane>(vehicle);
                    if (!CanNudgeForEmergencyCorridor(currentLane))
                        continue;

                    Entity roadOwner;
                    if (!TryGetLaneOwner(currentLane.m_Lane, out roadOwner))
                        continue;

                    float3 position = EntityManager.GetComponentData<ObjectTransform>(vehicle).m_Position;
                    if (!IsNearEmergencyCorridor(roadOwner, position, radiusSq))
                        continue;

                    ApplyEmergencyCorridorYield(vehicle, currentLane, sideNudge, yieldSpeed);
                }
            }
            finally
            {
                if (vehicles.IsCreated)
                    vehicles.Dispose();
            }
        }

        private static bool CanNudgeForEmergencyCorridor(VehicleCarCurrentLane currentLane)
        {
            const VehicleCarLaneFlags skipFlags =
                VehicleCarLaneFlags.Area |
                VehicleCarLaneFlags.Connection |
                VehicleCarLaneFlags.EndOfPath |
                VehicleCarLaneFlags.ParkingSpace |
                VehicleCarLaneFlags.TransformTarget;

            return currentLane.m_Lane != Entity.Null &&
                   currentLane.m_ChangeLane == Entity.Null &&
                   (currentLane.m_LaneFlags & skipFlags) == 0;
        }

        private bool IsNearEmergencyCorridor(Entity roadOwner, float3 position, float radiusSq)
        {
            for (int i = 0; i < m_EmergencyVehicles.Count; i++)
            {
                EmergencyVehicleSnapshot emergency = m_EmergencyVehicles[i];
                if (emergency.RoadOwner != roadOwner)
                    continue;

                float2 delta = new float2(position.x - emergency.Position.x, position.z - emergency.Position.z);
                if (math.lengthsq(delta) <= radiusSq)
                    return true;
            }

            return false;
        }

        private void ApplyEmergencyCorridorYield(Entity vehicle, VehicleCarCurrentLane currentLane, float sideNudge, float yieldSpeed)
        {
            float targetPosition = GetRightSideLanePosition(currentLane, sideNudge);
            currentLane.m_LanePosition = math.clamp(math.lerp(currentLane.m_LanePosition, targetPosition, 0.65f), -0.5f, 0.5f);
            EntityManager.SetComponentData(vehicle, currentLane);

            if (yieldSpeed <= 0.01f || !EntityManager.HasComponent<VehicleCarNavigation>(vehicle))
                return;

            VehicleCarNavigation navigation = EntityManager.GetComponentData<VehicleCarNavigation>(vehicle);
            if (math.abs(navigation.m_MaxSpeed) <= yieldSpeed)
                return;

            navigation.m_MaxSpeed = math.select(yieldSpeed, -yieldSpeed, navigation.m_MaxSpeed < 0f);
            EntityManager.SetComponentData(vehicle, navigation);
        }

        private static float GetRightSideLanePosition(VehicleCarCurrentLane currentLane, float sideNudge)
        {
            bool reverse = currentLane.m_CurvePosition.z < currentLane.m_CurvePosition.x;
            return math.select(sideNudge, -sideNudge, reverse);
        }

        private void TryStartNextClosure(Setting setting, float now)
        {
            int targetCount = GetTargetClosureCount(setting);
            if (m_Closures.Count >= targetCount || now < m_NextStartTime)
                return;

            if (TryCreateClosure(setting, now))
            {
                m_NextStartTime = now + math.max(1f, setting.TimeBetweenStartsSeconds);
            }
            else
            {
                m_NextStartTime = now + 10f;
            }
        }

        private bool TryCreateClosure(Setting setting, float now)
        {
            NativeArray<Entity> roads = m_RoadQuery.ToEntityArray(Allocator.Temp);
            try
            {
                if (roads.Length == 0)
                    return false;

                bool conditionDriven = IsConditionDrivenClosureCount(setting);
                int maxAttempts = conditionDriven
                    ? roads.Length
                    : math.min(roads.Length, math.max(1, (int)math.round(setting.CandidateScanLimit)));
                int targetCount = GetTargetClosureCount(setting);
                int availableSlots = math.max(1, targetCount - m_Closures.Count);
                List<ClosureCandidate> candidates = new List<ClosureCandidate>(maxAttempts);
                HashSet<Entity> scanned = new HashSet<Entity>();
                float badRoadThreshold = math.max(0f, setting.RoadConditionClosureThreshold);
                for (int i = 0; i < maxAttempts; i++)
                {
                    Entity edge = conditionDriven ? roads[i] : roads[m_Random.NextInt(0, roads.Length)];
                    if (!scanned.Add(edge))
                        continue;

                    if (!IsEligibleRoad(edge, setting, now))
                        continue;

                    List<LaneSnapshot> lanes;
                    if (!TryCollectLanes(edge, setting, out lanes))
                        continue;

                    float3 location = GetClosureLocation(edge, lanes);
                    List<ConnectionLaneSnapshot> connectionLanes = CollectConnectionLanes(lanes, setting);
                    float conditionScore = GetRoadConditionScore(edge, lanes);
                    if (conditionDriven && conditionScore < badRoadThreshold)
                        continue;

                    float clusterScore = setting.MergeNearbyConstructionSites ? GetNearbyConstructionScore(location, setting) : 0f;
                    float randomTieBreaker = m_Random.NextFloat(0f, 0.025f);
                    float score = setting.UseRoadConditionSelection
                        ? conditionScore * 2.0f + clusterScore * 4.0f + randomTieBreaker
                        : m_Random.NextFloat(0f, 1f) + clusterScore;

                    candidates.Add(new ClosureCandidate(edge, lanes, connectionLanes, location, conditionScore, score));
                }

                if (candidates.Count == 0)
                    return false;

                candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
                if (conditionDriven)
                {
                    ClosureCandidate conditionPrimary = candidates[0];
                    StartClosure(conditionPrimary, setting, now);

                    int conditionCreated = 1;
                    if (setting.MergeNearbyConstructionSites && availableSlots > conditionCreated)
                        conditionCreated += StartMergedNearbyClosures(conditionPrimary, candidates, setting, now, availableSlots - conditionCreated);

                    Mod.log.Info($"Road construction started {conditionCreated} limited condition-driven site(s), threshold {badRoadThreshold:0.00}, best score {conditionPrimary.ConditionScore:0.00}");
                    return true;
                }

                ClosureCandidate primary = candidates[0];
                StartClosure(primary, setting, now);

                int created = 1;
                if (setting.MergeNearbyConstructionSites && availableSlots > created)
                    created += StartMergedNearbyClosures(primary, candidates, setting, now, availableSlots - created);

                Mod.log.Info($"Road construction started {created} linked site(s); primary edge {primary.Edge.Index}, condition score {primary.ConditionScore:0.00}");
                return true;
            }
            finally
            {
                if (roads.IsCreated)
                    roads.Dispose();
            }
        }

        private bool IsConditionDrivenClosureCount(Setting setting)
        {
            return setting.UseRoadConditionSelection && setting.ConditionDrivenClosureCount;
        }

        private int GetTargetClosureCount(Setting setting)
        {
            return math.clamp((int)math.round(setting.ActiveClosureCount), 0, kMaxSafeActiveClosures);
        }

        private int StartConditionDrivenClosures(List<ClosureCandidate> candidates, Setting setting, float now, int availableSlots)
        {
            int created = 0;
            for (int i = 0; i < candidates.Count && created < availableSlots; i++)
            {
                ClosureCandidate candidate = candidates[i];
                if (IsAlreadyClosed(candidate.Edge))
                    continue;

                StartClosure(candidate, setting, now);
                created++;
            }

            return created;
        }

        private ConstructionClosure StartClosure(ClosureCandidate candidate, Setting setting, float now)
        {
            ConstructionClosure closure = new ConstructionClosure(candidate.Edge, candidate.Lanes, candidate.ConnectionLanes, candidate.Location, now);
            m_Closures.Add(closure);
            RefreshIcon(closure, setting);
            RefreshSupportVehicles(closure, setting, now);
            RefreshConstructionProps(closure, setting, false, false, false, false);
            return closure;
        }

        private int StartMergedNearbyClosures(ClosureCandidate primary, List<ClosureCandidate> candidates, Setting setting, float now, int extraSlots)
        {
            int created = 0;
            float radius = math.clamp(setting.ConstructionMergeRadiusMeters, 40f, 300f);
            float minimumCondition = setting.UseRoadConditionSelection
                ? math.max(math.max(0.05f, setting.RoadConditionClosureThreshold * 0.75f), primary.ConditionScore * 0.20f)
                : 0f;

            int mergeSlots = math.min(extraSlots, 3);
            for (int i = 1; i < candidates.Count && created < mergeSlots; i++)
            {
                ClosureCandidate candidate = candidates[i];
                if (candidate.Edge == primary.Edge ||
                    IsAlreadyClosed(candidate.Edge) ||
                    candidate.ConditionScore < minimumCondition ||
                    !IsNearAnyActiveClosure(candidate.Location, radius))
                {
                    continue;
                }

                StartClosure(candidate, setting, now);
                created++;
                Mod.log.Info($"Road construction merged nearby edge {candidate.Edge.Index} into a larger site near edge {primary.Edge.Index}");
            }

            return created;
        }

        private float GetRoadConditionScore(Entity edge, List<LaneSnapshot> lanes)
        {
            float score = 0f;
            if (EntityManager.HasComponent<NetCondition>(edge))
            {
                NetCondition condition = EntityManager.GetComponentData<NetCondition>(edge);
                score = math.max(score, math.cmax(condition.m_Wear));
            }

            for (int i = 0; i < lanes.Count; i++)
            {
                Entity lane = lanes[i].Lane;
                if (!EntityManager.Exists(lane) || !EntityManager.HasComponent<LaneCondition>(lane))
                    continue;

                LaneCondition condition = EntityManager.GetComponentData<LaneCondition>(lane);
                score = math.max(score, condition.m_Wear);
            }

            if (score <= 0.01f && HasHighwayLane(lanes))
                score = GetHighwayFallbackConditionScore(edge);

            return math.clamp(score, 0f, 2f);
        }

        private static bool HasHighwayLane(List<LaneSnapshot> lanes)
        {
            for (int i = 0; i < lanes.Count; i++)
            {
                if ((lanes[i].OriginalLane.m_Flags & CarLaneFlags.Highway) != 0)
                    return true;
            }

            return false;
        }

        private static float GetHighwayFallbackConditionScore(Entity edge)
        {
            unchecked
            {
                uint hash = (uint)edge.Index;
                hash ^= hash >> 16;
                hash *= 0x7feb352du;
                hash ^= hash >> 15;
                hash *= 0x846ca68bu;
                hash ^= hash >> 16;
                float variation = (hash & 1023u) / 1023f;
                return math.lerp(0.35f, 1.25f, variation);
            }
        }

        private float GetNearbyConstructionScore(float3 location, Setting setting)
        {
            if (m_Closures.Count == 0)
                return 0f;

            float radius = math.clamp(setting.ConstructionMergeRadiusMeters, 40f, 300f);
            float best = 0f;
            for (int i = 0; i < m_Closures.Count; i++)
            {
                float distance = DistanceXZ(location, m_Closures[i].Location);
                if (distance > radius)
                    continue;

                best = math.max(best, math.lerp(0.25f, 1.0f, 1f - distance / radius));
            }

            return best;
        }

        private bool IsNearAnyActiveClosure(float3 location, float radius)
        {
            for (int i = 0; i < m_Closures.Count; i++)
            {
                if (DistanceXZ(location, m_Closures[i].Location) <= radius)
                    return true;
            }

            return false;
        }

        private static float DistanceXZ(float3 a, float3 b)
        {
            return math.distance(new float2(a.x, a.z), new float2(b.x, b.z));
        }

        private bool HasVisualMergeNeighbor(ConstructionClosure closure, LaneSnapshot lane, bool atStart, float radius)
        {
            if (m_Closures.Count < 2)
                return false;

            float3 endpoint = SampleCurve(lane.Curve, atStart ? 0f : 1f);
            float threshold = math.clamp(radius, 28f, 140f);
            float side = math.sign(GetClosureSide(lane));

            for (int i = 0; i < m_Closures.Count; i++)
            {
                ConstructionClosure other = m_Closures[i];
                if (ReferenceEquals(other, closure) || other.Lanes.Count == 0)
                    continue;

                LaneSnapshot otherLane = other.Lanes[0];
                if (!IsSameTrafficDirection(lane.OriginalLane, otherLane.OriginalLane))
                    continue;

                if (math.sign(GetClosureSide(otherLane)) != side)
                    continue;

                float distanceToStart = DistanceXZ(endpoint, SampleCurve(otherLane.Curve, 0f));
                float distanceToEnd = DistanceXZ(endpoint, SampleCurve(otherLane.Curve, 1f));
                if (math.min(distanceToStart, distanceToEnd) <= threshold)
                    return true;
            }

            return false;
        }

        private bool IsEligibleRoad(Entity edge, Setting setting, float now)
        {
            if (!EntityManager.Exists(edge) || IsAlreadyClosed(edge) || IsOnCooldown(edge, now))
                return false;

            if (setting.AvoidOutsideConnections && EntityManager.HasComponent<NetOutsideConnection>(edge))
                return false;

            if (setting.AvoidOutsideConnections && EntityManager.HasComponent<NetEdge>(edge))
            {
                NetEdge netEdge = EntityManager.GetComponentData<NetEdge>(edge);
                if ((netEdge.m_Start != Entity.Null && EntityManager.HasComponent<NetOutsideConnection>(netEdge.m_Start)) ||
                    (netEdge.m_End != Entity.Null && EntityManager.HasComponent<NetOutsideConnection>(netEdge.m_End)))
                {
                    return false;
                }
            }

            if (!EntityManager.HasComponent<NetCurve>(edge))
                return false;

            NetCurve curve = EntityManager.GetComponentData<NetCurve>(edge);
            if (curve.m_Length < math.max(0f, setting.MinimumRoadLengthMeters))
                return false;

            if (setting.AvoidParkingAndAccessRoads && IsParkingOrAccessRoad(edge))
                return false;

            return EntityManager.HasComponent<NetSubLane>(edge);
        }

        private bool IsParkingOrAccessRoad(Entity edge)
        {
            if (EntityManager.HasComponent<Owner>(edge))
            {
                Entity owner = EntityManager.GetComponentData<Owner>(edge).m_Owner;
                if (owner != Entity.Null &&
                    EntityManager.Exists(owner) &&
                    (EntityManager.HasComponent<Game.Buildings.Building>(owner) ||
                     EntityManager.HasComponent<Game.Areas.Lot>(owner)))
                {
                    return true;
                }
            }

            if (!EntityManager.HasComponent<NetSubLane>(edge))
                return false;

            DynamicBuffer<NetSubLane> subLanes = EntityManager.GetBuffer<NetSubLane>(edge, true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity laneEntity = subLanes[i].m_SubLane;
                if (!EntityManager.Exists(laneEntity))
                    continue;

                if (EntityManager.HasComponent<GarageLane>(laneEntity) ||
                    EntityManager.HasComponent<AreaLane>(laneEntity))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryCollectLanes(Entity edge, Setting setting, out List<LaneSnapshot> lanes)
        {
            lanes = new List<LaneSnapshot>(8);
            List<LaneSnapshot> candidates = new List<LaneSnapshot>(8);
            DynamicBuffer<NetSubLane> subLanes = EntityManager.GetBuffer<NetSubLane>(edge, true);
            NetCurve edgeCurve = EntityManager.HasComponent<NetCurve>(edge)
                ? EntityManager.GetComponentData<NetCurve>(edge)
                : default;
            bool hasDedicatedBikeLane = false;

            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity laneEntity = subLanes[i].m_SubLane;
                if (setting.AvoidBikeLanes && IsDedicatedBikeLane(laneEntity))
                {
                    hasDedicatedBikeLane = true;
                    continue;
                }

                if (!EntityManager.Exists(laneEntity) ||
                    EntityManager.HasComponent<Deleted>(laneEntity) ||
                    EntityManager.HasComponent<Temp>(laneEntity) ||
                    !EntityManager.HasComponent<NetCarLane>(laneEntity))
                {
                    continue;
                }

                if (setting.AvoidOutsideConnections && EntityManager.HasComponent<NetOutsideConnection>(laneEntity))
                    return false;

                NetCarLane carLane = EntityManager.GetComponentData<NetCarLane>(laneEntity);
                if (!IsConstructableTrafficLane(laneEntity, carLane, setting.AvoidBikeLanes))
                {
                    hasDedicatedBikeLane = true;
                    continue;
                }

                if (!setting.AllowHighwayClosures && (carLane.m_Flags & CarLaneFlags.Highway) != 0)
                    return false;

                if (setting.AvoidParkingAndAccessRoads && IsParkingOrAccessLane(laneEntity, carLane))
                    continue;

                if (!EntityManager.HasComponent<NetCurve>(laneEntity))
                    continue;

                NetCurve laneCurve = EntityManager.GetComponentData<NetCurve>(laneEntity);
                candidates.Add(new LaneSnapshot(laneEntity, carLane, laneCurve));
            }

            if (setting.AvoidBikeLanes && hasDedicatedBikeLane)
                RemoveEdgeLanesBesideBikeLanes(candidates);

            RemoveTurnLanesWhenPossible(candidates);

            if (setting.RequireMultipleCarLanes &&
                (!setting.TemporaryAlternatingSignals || !HasOppositeDirectionPair(candidates)))
            {
                KeepOnlyLanesWithSameDirectionAlternative(candidates);
            }

            if (setting.AvoidMiddleLaneClosures && setting.SingleLaneOnly)
                PreferGeometricOutsideLanes(candidates, edgeCurve);

            PreferShoulderSideLanes(candidates, edgeCurve);

            if (candidates.Count == 0)
                return false;

            if (setting.SingleLaneOnly)
            {
                if (setting.RequireMultipleCarLanes && candidates.Count < 2)
                    return false;

                lanes.Add(candidates[0]);
            }
            else
            {
                lanes.AddRange(candidates);
            }

            return lanes.Count != 0;
        }

        private bool IsConstructableTrafficLane(Entity laneEntity, NetCarLane carLane, bool avoidBikeLanes)
        {
            if (avoidBikeLanes && HasBicyclePrefabName(laneEntity))
                return false;

            if (carLane.m_AccessRestriction == Entity.Null ||
                !EntityManager.Exists(carLane.m_AccessRestriction) ||
                !EntityManager.HasComponent<CarLaneData>(carLane.m_AccessRestriction))
            {
                return true;
            }

            if (avoidBikeLanes && HasBicyclePrefabName(carLane.m_AccessRestriction))
                return false;

            CarLaneData laneData = EntityManager.GetComponentData<CarLaneData>(carLane.m_AccessRestriction);
            if ((laneData.m_RoadTypes & RoadTypes.Car) == 0)
                return false;

            return !avoidBikeLanes || (laneData.m_RoadTypes & RoadTypes.Bicycle) == 0;
        }

        private bool IsDedicatedBikeLane(Entity laneEntity)
        {
            if (laneEntity == Entity.Null || !EntityManager.Exists(laneEntity))
                return false;

            if (HasBicyclePrefabName(laneEntity))
                return true;

            if (!EntityManager.HasComponent<NetCarLane>(laneEntity))
                return false;

            NetCarLane carLane = EntityManager.GetComponentData<NetCarLane>(laneEntity);
            if (carLane.m_AccessRestriction == Entity.Null ||
                !EntityManager.Exists(carLane.m_AccessRestriction) ||
                !EntityManager.HasComponent<CarLaneData>(carLane.m_AccessRestriction))
            {
                return false;
            }

            CarLaneData laneData = EntityManager.GetComponentData<CarLaneData>(carLane.m_AccessRestriction);
            return (laneData.m_RoadTypes & RoadTypes.Bicycle) != 0 &&
                   (laneData.m_RoadTypes & RoadTypes.Car) == 0;
        }

        private bool HasBicyclePrefabName(Entity entity)
        {
            if (entity == Entity.Null || !EntityManager.Exists(entity) || m_PrefabSystem == null)
                return false;

            Entity prefab = entity;
            if (EntityManager.HasComponent<PrefabRef>(entity))
            {
                PrefabRef prefabRef = EntityManager.GetComponentData<PrefabRef>(entity);
                prefab = prefabRef.m_Prefab;
            }

            if (prefab == Entity.Null)
                return false;

            string prefabName = m_PrefabSystem.GetPrefabName(prefab);
            if (string.IsNullOrEmpty(prefabName))
                return false;

            string name = prefabName.ToLowerInvariant();
            return name.Contains("bike") || name.Contains("bicycle") || name.Contains("cycleway");
        }

        private static void RemoveEdgeLanesBesideBikeLanes(List<LaneSnapshot> candidates)
        {
            if (candidates.Count <= 1)
                return;

            List<LaneSnapshot> interior = new List<LaneSnapshot>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                CarLaneFlags flags = candidates[i].OriginalLane.m_Flags;
                if ((flags & (CarLaneFlags.RightLimit | CarLaneFlags.LeftLimit)) == 0)
                    interior.Add(candidates[i]);
            }

            if (interior.Count == 0)
                return;

            candidates.Clear();
            candidates.AddRange(interior);
        }

        private static void RemoveTurnLanesWhenPossible(List<LaneSnapshot> candidates)
        {
            if (candidates.Count <= 1)
                return;

            List<LaneSnapshot> throughLanes = new List<LaneSnapshot>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (!IsTurnLane(candidates[i].OriginalLane))
                    throughLanes.Add(candidates[i]);
            }

            if (throughLanes.Count == 0)
                return;

            candidates.Clear();
            candidates.AddRange(throughLanes);
        }

        private static bool IsTurnLane(NetCarLane lane)
        {
            const CarLaneFlags turnFlags =
                CarLaneFlags.TurnLeft |
                CarLaneFlags.TurnRight |
                CarLaneFlags.UTurnLeft |
                CarLaneFlags.UTurnRight |
                CarLaneFlags.GentleTurnLeft |
                CarLaneFlags.GentleTurnRight;

            return (lane.m_Flags & turnFlags) != 0;
        }

        private bool IsParkingOrAccessLane(Entity laneEntity, NetCarLane carLane)
        {
            if ((carLane.m_Flags & CarLaneFlags.SideConnection) != 0)
                return true;

            return EntityManager.HasComponent<GarageLane>(laneEntity) ||
                   EntityManager.HasComponent<AreaLane>(laneEntity) ||
                   EntityManager.HasComponent<NetParkingLane>(laneEntity);
        }

        private static void KeepOnlyLanesWithSameDirectionAlternative(List<LaneSnapshot> candidates)
        {
            for (int i = candidates.Count - 1; i >= 0; i--)
            {
                if (CountSameDirectionLanes(candidates, candidates[i]) < 2)
                    candidates.RemoveAt(i);
            }
        }

        private static int CountSameDirectionLanes(List<LaneSnapshot> candidates, LaneSnapshot candidate)
        {
            int count = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (IsSameTrafficDirection(candidate.OriginalLane, candidates[i].OriginalLane))
                    count++;
            }

            return count;
        }

        private static bool HasOppositeDirectionPair(List<LaneSnapshot> candidates)
        {
            if (candidates.Count != 2)
                return false;

            return !IsSameTrafficDirection(candidates[0].OriginalLane, candidates[1].OriginalLane);
        }

        private static bool IsSameTrafficDirection(NetCarLane a, NetCarLane b)
        {
            const CarLaneFlags directionMask = CarLaneFlags.Invert | CarLaneFlags.Twoway;
            return a.m_CarriagewayGroup == b.m_CarriagewayGroup &&
                   (a.m_Flags & directionMask) == (b.m_Flags & directionMask);
        }

        private static void PreferGeometricOutsideLanes(List<LaneSnapshot> candidates, NetCurve edgeCurve)
        {
            if (candidates.Count <= 1)
                return;

            List<LaneSnapshot> geometricOutside = new List<LaneSnapshot>(candidates.Count);
            float3 center = SampleCurve(edgeCurve, 0.5f);
            float bestDistance = 0f;
            for (int i = 0; i < candidates.Count; i++)
            {
                float distance = math.distance(SampleCurve(candidates[i].Curve, 0.5f), center);
                if (distance > bestDistance)
                    bestDistance = distance;
            }

            if (bestDistance > 0.25f)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    float distance = math.distance(SampleCurve(candidates[i].Curve, 0.5f), center);
                    if (distance >= bestDistance - 0.35f)
                        geometricOutside.Add(candidates[i]);
                }
            }

            if (geometricOutside.Count != 0)
            {
                candidates.Clear();
                candidates.AddRange(geometricOutside);
                return;
            }

            List<LaneSnapshot> outside = new List<LaneSnapshot>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                if ((candidates[i].OriginalLane.m_Flags & CarLaneFlags.RightLimit) != 0)
                    outside.Add(candidates[i]);
            }

            if (outside.Count == 0)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    if ((candidates[i].OriginalLane.m_Flags & (CarLaneFlags.RightLimit | CarLaneFlags.LeftLimit)) != 0)
                        outside.Add(candidates[i]);
                }
            }

            if (outside.Count == 0)
                return;

            candidates.Clear();
            candidates.AddRange(outside);
        }

        private static void PreferShoulderSideLanes(List<LaneSnapshot> candidates, NetCurve edgeCurve)
        {
            if (candidates.Count <= 1)
                return;

            List<LaneSnapshot> shoulderLimit = new List<LaneSnapshot>(candidates.Count);
            float3 roadCenter = SampleCurve(edgeCurve, 0.5f);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (IsShoulderSideLimit(candidates[i], roadCenter))
                    shoulderLimit.Add(candidates[i]);
            }

            if (shoulderLimit.Count != 0)
            {
                candidates.Clear();
                candidates.AddRange(shoulderLimit);
                return;
            }

            List<LaneSnapshot> rightLimit = new List<LaneSnapshot>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                if ((candidates[i].OriginalLane.m_Flags & CarLaneFlags.RightLimit) != 0)
                    rightLimit.Add(candidates[i]);
            }

            if (rightLimit.Count != 0)
            {
                candidates.Clear();
                candidates.AddRange(rightLimit);
                return;
            }

            List<LaneSnapshot> anyLimit = new List<LaneSnapshot>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                if ((candidates[i].OriginalLane.m_Flags & (CarLaneFlags.RightLimit | CarLaneFlags.LeftLimit)) != 0)
                    anyLimit.Add(candidates[i]);
            }

            if (anyLimit.Count == 0)
                return;

            candidates.Clear();
            candidates.AddRange(anyLimit);
        }

        private static bool IsShoulderSideLimit(LaneSnapshot lane, float3 roadCenter)
        {
            CarLaneFlags flags = lane.OriginalLane.m_Flags;
            bool rightLimit = (flags & CarLaneFlags.RightLimit) != 0;
            bool leftLimit = (flags & CarLaneFlags.LeftLimit) != 0;
            if (!rightLimit && !leftLimit)
                return false;

            float3 laneCenter = SampleCurve(lane.Curve, 0.5f);
            float3 outward = laneCenter - roadCenter;
            outward.y = 0f;
            if (math.lengthsq(outward) < 0.01f)
                return rightLimit;

            outward = math.normalize(outward);
            float3 forward = GetCurveForward(lane.Curve, 0.5f);
            if ((flags & CarLaneFlags.Invert) != 0)
                forward = -forward;

            float3 trafficRight = GetCurveRight(forward);
            bool rightSideIsShoulder = math.dot(trafficRight, outward) >= 0f;
            return rightSideIsShoulder ? rightLimit : leftLimit;
        }

        private List<ConnectionLaneSnapshot> CollectConnectionLanes(List<LaneSnapshot> lanes, Setting setting)
        {
            List<ConnectionLaneSnapshot> connectionLanes = new List<ConnectionLaneSnapshot>(16);
            if (lanes.Count == 0 || m_ConnectionLaneQuery.IsEmptyIgnoreFilter)
                return connectionLanes;

            NativeArray<Entity> entities = m_ConnectionLaneQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < entities.Length; i++)
                {
                    Entity laneEntity = entities[i];
                    if (!EntityManager.Exists(laneEntity) ||
                        !EntityManager.HasComponent<NetConnectionLane>(laneEntity) ||
                        !EntityManager.HasComponent<NetLaneConnection>(laneEntity))
                    {
                        continue;
                    }

                    NetLaneConnection connection = EntityManager.GetComponentData<NetLaneConnection>(laneEntity);
                    if (!ReferencesClosedLane(connection, lanes) || ContainsConnectionSnapshot(connectionLanes, laneEntity))
                        continue;

                    NetConnectionLane connectionLane = EntityManager.GetComponentData<NetConnectionLane>(laneEntity);
                    connectionLanes.Add(new ConnectionLaneSnapshot(laneEntity, connectionLane));
                }
            }
            finally
            {
                if (entities.IsCreated)
                    entities.Dispose();
            }

            return connectionLanes;
        }

        private static bool ReferencesClosedLane(NetLaneConnection connection, List<LaneSnapshot> lanes)
        {
            for (int i = 0; i < lanes.Count; i++)
            {
                Entity lane = lanes[i].Lane;
                if (connection.m_StartLane == lane || connection.m_EndLane == lane)
                    return true;
            }

            return false;
        }

        private static bool ReferencesBlockedLane(NetLaneConnection connection, List<LaneSnapshot> lanes, List<ConnectionLaneSnapshot> connectionLanes)
        {
            if (ReferencesClosedLane(connection, lanes))
                return true;

            for (int i = 0; i < connectionLanes.Count; i++)
            {
                Entity lane = connectionLanes[i].Lane;
                if (connection.m_StartLane == lane || connection.m_EndLane == lane)
                    return true;
            }

            return false;
        }

        private static bool ContainsConnectionSnapshot(List<ConnectionLaneSnapshot> snapshots, Entity lane)
        {
            for (int i = 0; i < snapshots.Count; i++)
            {
                if (snapshots[i].Lane == lane)
                    return true;
            }

            return false;
        }

        private void RestoreExpiredClosures(float now)
        {
            for (int i = m_Closures.Count - 1; i >= 0; i--)
            {
                ConstructionClosure closure = m_Closures[i];
                if ((closure.WorkZoneActive && now >= closure.EndTime) || !EntityManager.Exists(closure.Edge))
                {
                    RestoreClosure(closure, now);
                    m_Closures.RemoveAt(i);
                }
            }
        }

        private void TrimToTargetClosureCount(Setting setting, float now)
        {
            int targetCount = GetTargetClosureCount(setting);
            if (targetCount == int.MaxValue)
                return;

            while (m_Closures.Count > targetCount)
            {
                int index = m_Closures.Count - 1;
                RestoreClosure(m_Closures[index], now);
                m_Closures.RemoveAt(index);
            }
        }

        private void RefreshActiveClosures(Setting setting, float now)
        {
            for (int i = 0; i < m_Closures.Count; i++)
            {
                ConstructionClosure closure = m_Closures[i];
                RefreshIcon(closure, setting);
                RefreshSupportVehicles(closure, setting, now);
                bool workZoneReady = IsWorkZoneReadyForTrafficControl(closure, setting, now);
                bool alternatingControl = workZoneReady && setting.TemporaryAlternatingSignals && IsTwoWayAlternatingCandidate(closure);

                if (workZoneReady)
                {
                    if (!closure.WorkZoneActive)
                    {
                        closure.WorkZoneActive = true;
                        closure.EndTime = now + math.max(1f, setting.ClosureDurationSeconds);
                    }

                    ApplyClosure(closure, setting, alternatingControl, now);
                }
                else
                {
                    RestoreClosureTrafficState(closure);
                }

                bool closedSignalGo;
                bool sharedSignalGo;
                GetAlternatingSignalState(closure, now, out closedSignalGo, out sharedSignalGo);
                RefreshConstructionProps(closure, setting, workZoneReady, alternatingControl, closedSignalGo, sharedSignalGo);
            }
        }

        private bool IsAlternatingControlCandidate(ConstructionClosure closure, Setting setting)
        {
            return setting.TemporaryAlternatingSignals && IsTwoWayAlternatingCandidate(closure);
        }

        private bool IsWorkZoneReadyForTrafficControl(ConstructionClosure closure, Setting setting, float now)
        {
            if (closure.WorkZoneActive)
                return true;

            if (!setting.WaitForSupportBeforeTrafficControl)
                return true;

            if (now < closure.NextSupportArrivalCheckTime)
                return closure.CachedWorkZoneReady;

            closure.NextSupportArrivalCheckTime = now + 1f;

            bool waitingForSupport = false;
            bool ready = true;

            if (setting.ShowConstructionSupportVehicle && closure.MaintenanceSupportRequest != Entity.Null)
            {
                waitingForSupport = true;
                ready &= HasArrivedSupportVehicle(closure.MaintenanceSupportRequest, closure.MaintenanceSupportTarget, true, out _);
            }

            if (setting.ShowPoliceSupportVehicle && closure.PoliceSupportRequest != Entity.Null)
            {
                waitingForSupport = true;
                ready &= HasArrivedSupportVehicle(closure.PoliceSupportRequest, closure.PoliceSupportSite, false, out _);
            }

            if (!waitingForSupport)
            {
                closure.CachedWorkZoneReady = true;
                return true;
            }

            if (now - closure.CreatedTime >= math.max(30f, setting.SupportArrivalTimeoutSeconds))
            {
                closure.SupportWaitTimedOut = true;
                closure.CachedWorkZoneReady = true;
                return true;
            }

            closure.CachedWorkZoneReady = ready;
            return ready;
        }

        private bool HasArrivedSupportVehicle(Entity request, Entity target, bool maintenance, out Entity vehicle)
        {
            vehicle = Entity.Null;
            if (request == Entity.Null || target == Entity.Null || m_ServiceVehicleQuery.IsEmptyIgnoreFilter)
                return false;

            float3 targetPosition;
            bool hasTargetPosition = TryGetTransformPosition(target, out targetPosition);
            NativeArray<Entity> vehicles = m_ServiceVehicleQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < vehicles.Length; i++)
                {
                    Entity candidate = vehicles[i];
                    if (!EntityManager.Exists(candidate) || !EntityManager.HasBuffer<ServiceDispatch>(candidate))
                        continue;

                    if (maintenance && !EntityManager.HasComponent<VehicleMaintenanceVehicle>(candidate))
                        continue;
                    if (!maintenance && !EntityManager.HasComponent<VehiclePoliceCar>(candidate))
                        continue;

                    DynamicBuffer<ServiceDispatch> dispatches = EntityManager.GetBuffer<ServiceDispatch>(candidate, true);
                    if (!ContainsDispatchRequest(dispatches, request))
                        continue;

                    vehicle = candidate;
                    if (maintenance)
                    {
                        VehicleMaintenanceVehicle data = EntityManager.GetComponentData<VehicleMaintenanceVehicle>(candidate);
                        if ((data.m_State & (VehicleMaintenanceVehicleFlags.Working | VehicleMaintenanceVehicleFlags.TryWork)) != 0)
                            return true;
                    }
                    else
                    {
                        VehiclePoliceCar data = EntityManager.GetComponentData<VehiclePoliceCar>(candidate);
                        if ((data.m_State & VehiclePoliceCarFlags.AtTarget) != 0)
                            return true;
                    }

                    if (hasTargetPosition && EntityManager.HasComponent<ObjectTransform>(candidate))
                    {
                        ObjectTransform transform = EntityManager.GetComponentData<ObjectTransform>(candidate);
                        if (math.distance(transform.m_Position, targetPosition) <= 34f)
                            return true;
                    }
                }
            }
            finally
            {
                if (vehicles.IsCreated)
                    vehicles.Dispose();
            }

            return false;
        }

        private bool TryGetTransformPosition(Entity entity, out float3 position)
        {
            position = float3.zero;
            if (entity == Entity.Null || !EntityManager.Exists(entity) || !EntityManager.HasComponent<ObjectTransform>(entity))
                return false;

            position = EntityManager.GetComponentData<ObjectTransform>(entity).m_Position;
            return true;
        }

        private static bool ContainsDispatchRequest(DynamicBuffer<ServiceDispatch> dispatches, Entity request)
        {
            for (int i = 0; i < dispatches.Length; i++)
            {
                if (dispatches[i].m_Request == request)
                    return true;
            }

            return false;
        }

        private void ApplyClosure(ConstructionClosure closure, Setting setting, bool alternatingControl, float now)
        {
            RefreshConnectionSnapshots(closure, setting);

            if (alternatingControl)
            {
                RestoreConnectionLanes(closure);
                RemovePhysicalLaneBlockers(closure);
                ApplyTemporaryAlternatingSignals(closure, setting, now);
                closure.UseAlternatingControl = true;
                MarkPathfindUpdated(closure.Edge);
                if (EntityManager.Exists(closure.Edge) && EntityManager.HasComponent<NetEdge>(closure.Edge))
                {
                    NetEdge edge = EntityManager.GetComponentData<NetEdge>(closure.Edge);
                    MarkPathfindUpdated(edge.m_Start);
                    MarkPathfindUpdated(edge.m_End);
                }
                return;
            }

            if (closure.UseAlternatingControl)
                RestoreTemporaryLaneSignals(closure);

            for (int i = 0; i < closure.Lanes.Count; i++)
            {
                LaneSnapshot snapshot = closure.Lanes[i];
                if (!EntityManager.Exists(snapshot.Lane) || !EntityManager.HasComponent<NetCarLane>(snapshot.Lane))
                    continue;

                NetCarLane current = EntityManager.GetComponentData<NetCarLane>(snapshot.Lane);
                NetCarLane closed = BuildClosedLane(current, snapshot.Lane);
                if (!LaneEquals(current, closed))
                {
                    EntityManager.SetComponentData(snapshot.Lane, closed);
                    MarkPathfindUpdated(snapshot.Lane);
                }
            }

            ApplyConnectionClosures(closure, setting);
            RefreshPhysicalLaneBlockers(closure, setting);

            closure.UseAlternatingControl = false;
            MarkPathfindUpdated(closure.Edge);
            if (EntityManager.Exists(closure.Edge) && EntityManager.HasComponent<NetEdge>(closure.Edge))
            {
                NetEdge edge = EntityManager.GetComponentData<NetEdge>(closure.Edge);
                MarkPathfindUpdated(edge.m_Start);
                MarkPathfindUpdated(edge.m_End);
            }
        }

        private void RefreshPhysicalLaneBlockers(ConstructionClosure closure, Setting setting)
        {
            if (!setting.HardLaneClosure || !setting.UsePhysicalLaneBlockers || closure.Lanes.Count == 0)
            {
                RemovePhysicalLaneBlockers(closure);
                closure.UsePhysicalLaneBlockers = false;
                return;
            }

            float2 curvePosition = new float2(0f, 1f);
            for (int i = 0; i < closure.Lanes.Count; i++)
            {
                LaneSnapshot snapshot = closure.Lanes[i];
                if (!EntityManager.Exists(snapshot.Lane) || !EntityManager.HasComponent<NetCarLane>(snapshot.Lane))
                    continue;

                Entity blocker = GetOrCreateLaneBlocker(closure, snapshot);
                if (blocker == Entity.Null)
                    continue;

                AddOrUpdateLaneObject(snapshot.Lane, blocker, curvePosition);
                EntityManager.SetComponentData(blocker, new ConstructionLaneBlocker
                {
                    Lane = snapshot.Lane,
                    CurvePosition = curvePosition
                });

                ObjectTransform transform = new ObjectTransform(SampleCurve(snapshot.Curve, 0.5f), GetRotationFromForward(GetCurveForward(snapshot.Curve, 0.5f)));
                if (EntityManager.HasComponent<ObjectTransform>(blocker))
                    EntityManager.SetComponentData(blocker, transform);
                else
                    EntityManager.AddComponentData(blocker, transform);

                if (!EntityManager.HasComponent<Updated>(blocker))
                    EntityManager.AddComponent<Updated>(blocker);

                MarkLaneAndOwnerPathfindUpdated(snapshot.Lane);
            }

            closure.UsePhysicalLaneBlockers = true;
        }

        private Entity GetOrCreateLaneBlocker(ConstructionClosure closure, LaneSnapshot snapshot)
        {
            for (int i = 0; i < closure.LaneBlockers.Count; i++)
            {
                LaneBlockerSnapshot blocker = closure.LaneBlockers[i];
                if (blocker.Lane == snapshot.Lane && blocker.Blocker != Entity.Null && EntityManager.Exists(blocker.Blocker))
                    return blocker.Blocker;
            }

            Entity entity = EntityManager.CreateEntity();
            EntityManager.AddComponentData(entity, new ConstructionLaneBlocker
            {
                Lane = snapshot.Lane,
                CurvePosition = new float2(0f, 1f)
            });
            closure.LaneBlockers.Add(new LaneBlockerSnapshot(snapshot.Lane, entity));
            return entity;
        }

        private void AddOrUpdateLaneObject(Entity lane, Entity blocker, float2 curvePosition)
        {
            if (lane == Entity.Null || blocker == Entity.Null || !EntityManager.Exists(lane))
                return;

            DynamicBuffer<LaneObject> laneObjects = EntityManager.HasBuffer<LaneObject>(lane)
                ? EntityManager.GetBuffer<LaneObject>(lane)
                : EntityManager.AddBuffer<LaneObject>(lane);

            NetUtils.UpdateLaneObject(laneObjects, blocker, curvePosition);
        }

        private void RemovePhysicalLaneBlockers(ConstructionClosure closure)
        {
            for (int i = 0; i < closure.LaneBlockers.Count; i++)
            {
                LaneBlockerSnapshot blocker = closure.LaneBlockers[i];
                RemoveLaneObject(blocker.Lane, blocker.Blocker);
                if (blocker.Blocker != Entity.Null && EntityManager.Exists(blocker.Blocker))
                    EntityManager.DestroyEntity(blocker.Blocker);
            }

            closure.LaneBlockers.Clear();
            closure.UsePhysicalLaneBlockers = false;
        }

        private void RemoveLaneObject(Entity lane, Entity blocker)
        {
            if (lane == Entity.Null || blocker == Entity.Null || !EntityManager.Exists(lane) || !EntityManager.HasBuffer<LaneObject>(lane))
                return;

            DynamicBuffer<LaneObject> laneObjects = EntityManager.GetBuffer<LaneObject>(lane);
            NetUtils.RemoveLaneObject(laneObjects, blocker);
            MarkLaneAndOwnerPathfindUpdated(lane);
        }

        private void RefreshConnectionSnapshots(ConstructionClosure closure, Setting setting)
        {
            if (closure.Lanes.Count == 0 || m_ConnectionLaneQuery.IsEmptyIgnoreFilter)
                return;

            NativeArray<Entity> entities = m_ConnectionLaneQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    bool changed = false;
                    for (int i = 0; i < entities.Length; i++)
                    {
                        Entity laneEntity = entities[i];
                        if (!EntityManager.Exists(laneEntity) ||
                            !EntityManager.HasComponent<NetConnectionLane>(laneEntity) ||
                            !EntityManager.HasComponent<NetLaneConnection>(laneEntity) ||
                            ContainsConnectionSnapshot(closure.ConnectionLanes, laneEntity))
                        {
                            continue;
                        }

                        NetLaneConnection connection = EntityManager.GetComponentData<NetLaneConnection>(laneEntity);
                        if (!ReferencesBlockedLane(connection, closure.Lanes, closure.ConnectionLanes))
                            continue;

                        NetConnectionLane connectionLane = EntityManager.GetComponentData<NetConnectionLane>(laneEntity);
                        closure.ConnectionLanes.Add(new ConnectionLaneSnapshot(laneEntity, connectionLane));
                        changed = true;
                    }

                    if (!changed)
                        break;
                }
            }
            finally
            {
                if (entities.IsCreated)
                    entities.Dispose();
            }
        }

        private void ApplyConnectionClosures(ConstructionClosure closure, Setting setting)
        {
            if (closure.ConnectionLanes.Count == 0)
                return;

            for (int i = 0; i < closure.ConnectionLanes.Count; i++)
            {
                ConnectionLaneSnapshot snapshot = closure.ConnectionLanes[i];
                if (!EntityManager.Exists(snapshot.Lane) || !EntityManager.HasComponent<NetConnectionLane>(snapshot.Lane))
                    continue;

                NetConnectionLane current = EntityManager.GetComponentData<NetConnectionLane>(snapshot.Lane);
                NetConnectionLane closed = BuildClosedConnectionLane(current, snapshot.Lane);
                if (!ConnectionLaneEquals(current, closed))
                {
                    EntityManager.SetComponentData(snapshot.Lane, closed);
                    MarkPathfindUpdated(snapshot.Lane);
                }
            }
        }

        private void RestoreConnectionLanes(ConstructionClosure closure)
        {
            RestoreConnectionSnapshotList(closure.ConnectionLanes);
            RestoreConnectionSnapshotList(closure.AlternatingEntryConnectionLanes);
            closure.AlternatingEntryConnectionLanes.Clear();
        }

        private void RestoreConnectionSnapshotList(List<ConnectionLaneSnapshot> snapshots)
        {
            for (int i = 0; i < snapshots.Count; i++)
            {
                ConnectionLaneSnapshot snapshot = snapshots[i];
                if (!EntityManager.Exists(snapshot.Lane) || !EntityManager.HasComponent<NetConnectionLane>(snapshot.Lane))
                    continue;

                EntityManager.SetComponentData(snapshot.Lane, snapshot.OriginalLane);
                MarkPathfindUpdated(snapshot.Lane);
            }
        }

        private void AddConnectionSnapshotIfMissing(List<ConnectionLaneSnapshot> snapshots, Entity lane)
        {
            if (ContainsConnectionSnapshot(snapshots, lane) ||
                !EntityManager.Exists(lane) ||
                !EntityManager.HasComponent<NetConnectionLane>(lane))
            {
                return;
            }

            NetConnectionLane connectionLane = EntityManager.GetComponentData<NetConnectionLane>(lane);
            snapshots.Add(new ConnectionLaneSnapshot(lane, connectionLane));
        }

        private static void GetAlternatingSignalState(ConstructionClosure closure, float now, out bool closedGo, out bool sharedGo)
        {
            closedGo = false;
            sharedGo = false;

            float laneLength = 70f;
            if (closure != null && closure.Lanes.Count != 0)
                laneLength = math.max(30f, closure.Lanes[0].Curve.m_Length);

            float greenSeconds = math.clamp(laneLength / 4.5f, 18f, 30f);
            float clearanceSeconds = math.clamp(laneLength / 7.5f, 8f, 18f);
            float cycleSeconds = greenSeconds + clearanceSeconds + greenSeconds + clearanceSeconds;
            float cycleTime = now - math.floor(now / cycleSeconds) * cycleSeconds;

            if (cycleTime < greenSeconds)
            {
                closedGo = true;
                return;
            }

            cycleTime -= greenSeconds + clearanceSeconds;
            if (cycleTime >= 0f && cycleTime < greenSeconds)
                sharedGo = true;
        }

        private bool IsTwoWayAlternatingCandidate(ConstructionClosure closure)
        {
            if (closure.Lanes.Count != 1 ||
                closure.Edge == Entity.Null ||
                !EntityManager.Exists(closure.Edge) ||
                !EntityManager.HasBuffer<NetSubLane>(closure.Edge))
            {
                return false;
            }

            LaneSnapshot closedLane = closure.Lanes[0];
            DynamicBuffer<NetSubLane> subLanes = EntityManager.GetBuffer<NetSubLane>(closure.Edge, true);
            int carLaneCount = 0;
            bool foundClosedLane = false;
            bool foundOppositeLane = false;

            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity laneEntity = subLanes[i].m_SubLane;
                if (!EntityManager.Exists(laneEntity) || !EntityManager.HasComponent<NetCarLane>(laneEntity))
                    continue;

                NetCarLane carLane = EntityManager.GetComponentData<NetCarLane>(laneEntity);
                if (IsParkingOrAccessLane(laneEntity, carLane))
                    continue;

                carLaneCount++;
                if (laneEntity == closedLane.Lane)
                {
                    foundClosedLane = true;
                    continue;
                }

                if (!IsSameTrafficDirection(closedLane.OriginalLane, carLane))
                    foundOppositeLane = true;
            }

            return foundClosedLane && foundOppositeLane && carLaneCount == 2;
        }

        private void ApplyTemporaryAlternatingSignals(ConstructionClosure closure, Setting setting, float now)
        {
            if (closure.Edge == Entity.Null ||
                !EntityManager.Exists(closure.Edge) ||
                !EntityManager.HasBuffer<NetSubLane>(closure.Edge) ||
                closure.Lanes.Count == 0)
            {
                RestoreTemporaryLaneSignals(closure);
                return;
            }

            bool closedGo;
            bool sharedGo;
            GetAlternatingSignalState(closure, now, out closedGo, out sharedGo);
            LaneSnapshot closedLane = closure.Lanes[0];
            Entity sharedLane;
            NetCurve sharedCurve;
            if (!TryGetAlternatingSharedLane(closure, out sharedLane, out sharedCurve))
            {
                RestoreTemporaryLaneSignals(closure);
                return;
            }

            NetCurve closedControlCurve = AlignCurveDirection(sharedCurve, closedLane.Curve);
            DynamicBuffer<NetSubLane> subLanes = EntityManager.GetBuffer<NetSubLane>(closure.Edge, true);

            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity laneEntity = subLanes[i].m_SubLane;
                if (!EntityManager.Exists(laneEntity) || !EntityManager.HasComponent<NetCarLane>(laneEntity))
                    continue;

                NetCarLane current = EntityManager.GetComponentData<NetCarLane>(laneEntity);
                if (IsParkingOrAccessLane(laneEntity, current))
                    continue;

                NetCarLane original = GetOriginalAlternatingLane(closure, laneEntity, current);
                CaptureAlternatingSignalSnapshot(closure, laneEntity, original);

                if (laneEntity == closedLane.Lane)
                {
                    NetCarLane borrowedLane = BuildAlternatingConstructionLane(original);
                    if (!closedGo)
                        ApplyAlternatingEntryBlock(ref borrowedLane);

                    if (!LaneEquals(current, borrowedLane))
                    {
                        EntityManager.SetComponentData(laneEntity, borrowedLane);
                        MarkLaneAndOwnerPathfindUpdated(laneEntity);
                    }

                    if (EntityManager.HasComponent<NetCurve>(laneEntity))
                    {
                        EntityManager.SetComponentData(laneEntity, closedControlCurve);
                        MarkLaneAndOwnerPathfindUpdated(laneEntity);
                    }

                    LaneSignal borrowedSignal = new LaneSignal
                    {
                        m_Petitioner = closure.Edge,
                        m_Blocker = closure.Edge,
                        m_GroupMask = 1,
                        m_Priority = 127,
                        m_Default = (sbyte)(closedGo ? 1 : 0),
                        m_Signal = closedGo ? LaneSignalType.Go : LaneSignalType.Stop,
                        m_Flags = LaneSignalFlags.Physical | LaneSignalFlags.CanExtend
                    };

                    if (EntityManager.HasComponent<LaneSignal>(laneEntity))
                        EntityManager.SetComponentData(laneEntity, borrowedSignal);
                    else
                        EntityManager.AddComponentData(laneEntity, borrowedSignal);

                    MarkLaneAndOwnerPathfindUpdated(laneEntity);
                    continue;
                }

                bool signalGo = laneEntity == sharedLane ? sharedGo : closedGo;
                NetCarLane controlled = BuildAlternatingConstructionLane(original);
                if (laneEntity == sharedLane && !sharedGo)
                    ApplyAlternatingEntryBlock(ref controlled);

                if (!LaneEquals(current, controlled))
                {
                    EntityManager.SetComponentData(laneEntity, controlled);
                    MarkLaneAndOwnerPathfindUpdated(laneEntity);
                }

                LaneSignal signal = new LaneSignal
                {
                    m_Petitioner = closure.Edge,
                    m_Blocker = closure.Edge,
                    m_GroupMask = (ushort)(laneEntity == sharedLane ? 2 : 1),
                    m_Priority = 127,
                    m_Default = (sbyte)(signalGo ? 1 : 0),
                    m_Signal = signalGo ? LaneSignalType.Go : LaneSignalType.Stop,
                    m_Flags = LaneSignalFlags.Physical | LaneSignalFlags.CanExtend
                };

                if (EntityManager.HasComponent<LaneSignal>(laneEntity))
                    EntityManager.SetComponentData(laneEntity, signal);
                else
                    EntityManager.AddComponentData(laneEntity, signal);

                MarkLaneAndOwnerPathfindUpdated(laneEntity);
            }

            ApplyAlternatingEntryGate(closure, closedLane.Lane, closedGo, sharedLane, sharedGo);
            RefreshAlternatingEntryBlockers(closure, closedLane.Lane, closedGo, closedControlCurve, sharedLane, sharedGo, sharedCurve);
        }

        private void ApplyAlternatingEntryGate(ConstructionClosure closure, Entity closedLane, bool closedGo, Entity sharedLane, bool sharedGo)
        {
            if (m_ConnectionLaneQuery.IsEmptyIgnoreFilter)
                return;

            NativeArray<Entity> lanes = m_ConnectionLaneQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < lanes.Length; i++)
                {
                    Entity connectionEntity = lanes[i];
                    if (!EntityManager.Exists(connectionEntity) ||
                        !EntityManager.HasComponent<NetConnectionLane>(connectionEntity) ||
                        !EntityManager.HasComponent<NetLaneConnection>(connectionEntity))
                    {
                        continue;
                    }

                    NetLaneConnection connection = EntityManager.GetComponentData<NetLaneConnection>(connectionEntity);
                    bool blocksClosed = (connection.m_StartLane == closedLane || connection.m_EndLane == closedLane) && !closedGo;
                    bool blocksShared = (connection.m_StartLane == sharedLane || connection.m_EndLane == sharedLane) && !sharedGo;
                    if (!blocksClosed && !blocksShared)
                        continue;

                    AddConnectionSnapshotIfMissing(closure.AlternatingEntryConnectionLanes, connectionEntity);
                    NetConnectionLane current = EntityManager.GetComponentData<NetConnectionLane>(connectionEntity);
                    NetConnectionLane closed = BuildClosedConnectionLane(current, connectionEntity);
                    if (!ConnectionLaneEquals(current, closed))
                    {
                        EntityManager.SetComponentData(connectionEntity, closed);
                        MarkPathfindUpdated(connectionEntity);
                    }
                }
            }
            finally
            {
                if (lanes.IsCreated)
                    lanes.Dispose();
            }
        }

        private void RefreshAlternatingEntryBlockers(ConstructionClosure closure, Entity closedLane, bool closedGo, NetCurve closedCurve, Entity sharedLane, bool sharedGo, NetCurve sharedCurve)
        {
            RemoveAlternatingEntryBlockers(closure);

            if (!closedGo)
                AddAlternatingEntryBlocker(closure, closedLane, closedCurve);
            if (!sharedGo)
                AddAlternatingEntryBlocker(closure, sharedLane, sharedCurve);
        }

        private void AddAlternatingEntryBlocker(ConstructionClosure closure, Entity lane, NetCurve curve)
        {
            if (lane == Entity.Null || !EntityManager.Exists(lane))
                return;

            float2 curvePosition = new float2(0f, kAlternatingEntryGateLength);
            Entity blocker = EntityManager.CreateEntity();
            EntityManager.AddComponentData(blocker, new ConstructionLaneBlocker
            {
                Lane = lane,
                CurvePosition = curvePosition
            });

            closure.AlternatingEntryBlockers.Add(new LaneBlockerSnapshot(lane, blocker));
            AddOrUpdateLaneObject(lane, blocker, curvePosition);

            float t = math.clamp(kAlternatingEntryGateVisualT, 0f, 1f);
            ObjectTransform transform = new ObjectTransform(SampleCurve(curve, t), GetRotationFromForward(GetCurveForward(curve, t)));
            EntityManager.AddComponentData(blocker, transform);
            EntityManager.AddComponent<Updated>(blocker);

            MarkLaneAndOwnerPathfindUpdated(lane);
        }

        private void RemoveAlternatingEntryBlockers(ConstructionClosure closure)
        {
            for (int i = 0; i < closure.AlternatingEntryBlockers.Count; i++)
            {
                LaneBlockerSnapshot blocker = closure.AlternatingEntryBlockers[i];
                RemoveLaneObject(blocker.Lane, blocker.Blocker);
                if (blocker.Blocker != Entity.Null && EntityManager.Exists(blocker.Blocker))
                    EntityManager.DestroyEntity(blocker.Blocker);
            }

            closure.AlternatingEntryBlockers.Clear();
        }

        private bool TryGetAlternatingSharedLane(ConstructionClosure closure, out Entity sharedLane, out NetCurve sharedCurve)
        {
            sharedLane = Entity.Null;
            sharedCurve = default;

            if (closure.Lanes.Count == 0 ||
                closure.Edge == Entity.Null ||
                !EntityManager.Exists(closure.Edge) ||
                !EntityManager.HasBuffer<NetSubLane>(closure.Edge))
            {
                return false;
            }

            LaneSnapshot closedLane = closure.Lanes[0];
            DynamicBuffer<NetSubLane> subLanes = EntityManager.GetBuffer<NetSubLane>(closure.Edge, true);
            for (int i = 0; i < subLanes.Length; i++)
            {
                Entity laneEntity = subLanes[i].m_SubLane;
                if (laneEntity == closedLane.Lane ||
                    !EntityManager.Exists(laneEntity) ||
                    !EntityManager.HasComponent<NetCarLane>(laneEntity) ||
                    !EntityManager.HasComponent<NetCurve>(laneEntity))
                {
                    continue;
                }

                NetCarLane currentLane = EntityManager.GetComponentData<NetCarLane>(laneEntity);
                if (IsParkingOrAccessLane(laneEntity, currentLane))
                    continue;

                NetCarLane originalLane = GetOriginalAlternatingLane(closure, laneEntity, currentLane);
                if (IsSameTrafficDirection(closedLane.OriginalLane, originalLane))
                    continue;

                sharedLane = laneEntity;
                sharedCurve = EntityManager.GetComponentData<NetCurve>(laneEntity);
                return true;
            }

            return false;
        }

        private void CaptureAlternatingSignalSnapshot(ConstructionClosure closure, Entity laneEntity, NetCarLane originalLane)
        {
            for (int i = 0; i < closure.AlternatingSignalSnapshots.Count; i++)
            {
                if (closure.AlternatingSignalSnapshots[i].Lane == laneEntity)
                    return;
            }

            bool hadSignal = EntityManager.HasComponent<LaneSignal>(laneEntity);
            LaneSignal originalSignal = hadSignal ? EntityManager.GetComponentData<LaneSignal>(laneEntity) : default;
            closure.AlternatingSignalSnapshots.Add(new AlternatingSignalSnapshot(laneEntity, originalLane, hadSignal, originalSignal));
        }

        private static NetCarLane GetOriginalAlternatingLane(ConstructionClosure closure, Entity laneEntity, NetCarLane current)
        {
            for (int i = 0; i < closure.Lanes.Count; i++)
            {
                if (closure.Lanes[i].Lane == laneEntity)
                    return closure.Lanes[i].OriginalLane;
            }

            for (int i = 0; i < closure.AlternatingSignalSnapshots.Count; i++)
            {
                AlternatingSignalSnapshot snapshot = closure.AlternatingSignalSnapshots[i];
                if (snapshot.Lane == laneEntity)
                    return snapshot.OriginalLane;
            }

            return current;
        }

        private void RestoreTemporaryLaneSignals(ConstructionClosure closure)
        {
            RemoveAlternatingEntryBlockers(closure);

            for (int i = 0; i < closure.AlternatingSignalSnapshots.Count; i++)
            {
                AlternatingSignalSnapshot snapshot = closure.AlternatingSignalSnapshots[i];
                if (!EntityManager.Exists(snapshot.Lane))
                    continue;

                if (EntityManager.HasComponent<NetCarLane>(snapshot.Lane))
                    EntityManager.SetComponentData(snapshot.Lane, snapshot.OriginalLane);
                RestoreAlternatingLaneCurve(closure, snapshot.Lane);

                if (snapshot.HadLaneSignal)
                {
                    if (EntityManager.HasComponent<LaneSignal>(snapshot.Lane))
                        EntityManager.SetComponentData(snapshot.Lane, snapshot.OriginalLaneSignal);
                    else
                        EntityManager.AddComponentData(snapshot.Lane, snapshot.OriginalLaneSignal);
                }
                else if (EntityManager.HasComponent<LaneSignal>(snapshot.Lane))
                {
                    EntityManager.RemoveComponent<LaneSignal>(snapshot.Lane);
                }

                MarkLaneAndOwnerPathfindUpdated(snapshot.Lane);
            }

            closure.AlternatingSignalSnapshots.Clear();
            closure.UseAlternatingControl = false;
        }

        private void RestoreAlternatingLaneCurve(ConstructionClosure closure, Entity lane)
        {
            if (lane == Entity.Null || !EntityManager.Exists(lane) || !EntityManager.HasComponent<NetCurve>(lane))
                return;

            for (int i = 0; i < closure.Lanes.Count; i++)
            {
                LaneSnapshot snapshot = closure.Lanes[i];
                if (snapshot.Lane != lane)
                    continue;

                EntityManager.SetComponentData(lane, snapshot.Curve);
                MarkLaneAndOwnerPathfindUpdated(lane);
                return;
            }
        }

        private void RestoreClosureTrafficState(ConstructionClosure closure)
        {
            RemovePhysicalLaneBlockers(closure);
            RestoreTemporaryLaneSignals(closure);

            for (int i = 0; i < closure.Lanes.Count; i++)
            {
                LaneSnapshot snapshot = closure.Lanes[i];
                if (!EntityManager.Exists(snapshot.Lane) || !EntityManager.HasComponent<NetCarLane>(snapshot.Lane))
                    continue;

                EntityManager.SetComponentData(snapshot.Lane, snapshot.OriginalLane);
                MarkLaneAndOwnerPathfindUpdated(snapshot.Lane);
            }

            RestoreConnectionLanes(closure);
            closure.UseAlternatingControl = false;
        }

        private void RefreshConstructionProps(ConstructionClosure closure, Setting setting, bool workZoneReady, bool alternatingControl, bool alternatingSignalPhase, bool alternatingSharedSignalGo)
        {
            int propCount = math.max(0, (int)math.round(setting.ConstructionPropCount));
            bool includeEquipment = setting.IncludeEquipmentProps && !setting.ShowConstructionSupportVehicle;
            bool useGeneratedProps = setting.UseGeneratedConstructionProps;
            bool showMaintenanceSupport = false;
            bool showPoliceSupport = false;
            bool fullSegmentWorkZones = setting.FullSegmentWorkZones;
            bool showRoadDamageVisuals = setting.ShowRoadDamageVisuals;
            bool stagedOnly = !workZoneReady;
            bool showTemporarySignals = alternatingControl && setting.TemporaryAlternatingSignals;
            bool visualMergeStart = false;
            bool visualMergeEnd = false;
            if (fullSegmentWorkZones && setting.MergeNearbyConstructionSites && closure.Lanes.Count != 0)
            {
                float mergeRadius = math.clamp(setting.ConstructionMergeRadiusMeters, 35f, 140f);
                LaneSnapshot lane = closure.Lanes[0];
                visualMergeStart = HasVisualMergeNeighbor(closure, lane, true, mergeRadius);
                visualMergeEnd = HasVisualMergeNeighbor(closure, lane, false, mergeRadius);
            }

            if (!setting.ShowConstructionProps || propCount == 0)
            {
                RemoveConstructionProps(closure);
                return;
            }

            if ((closure.Props.Count != 0 || closure.VisualProps.Count != 0) &&
                closure.PropCount == propCount &&
                closure.IncludeEquipmentProps == includeEquipment &&
                closure.UseGeneratedProps == useGeneratedProps &&
                closure.ShowMaintenanceSupportVehicle == showMaintenanceSupport &&
                closure.ShowPoliceSupportVehicle == showPoliceSupport &&
                closure.FullSegmentWorkZones == fullSegmentWorkZones &&
                closure.ShowRoadDamageVisuals == showRoadDamageVisuals &&
                closure.StagedOnlyProps == stagedOnly &&
                closure.ShowTemporarySignals == showTemporarySignals &&
                closure.AlternatingSignalPhase == alternatingSignalPhase &&
                closure.AlternatingSharedSignalGo == alternatingSharedSignalGo &&
                closure.VisualMergeStart == visualMergeStart &&
                closure.VisualMergeEnd == visualMergeEnd)
            {
                return;
            }

            RemoveConstructionProps(closure);
            SpawnConstructionProps(closure, propCount, includeEquipment, useGeneratedProps, showMaintenanceSupport, showPoliceSupport, fullSegmentWorkZones, showRoadDamageVisuals, !stagedOnly, showTemporarySignals, alternatingSignalPhase, alternatingSharedSignalGo, visualMergeStart, visualMergeEnd);
            closure.PropCount = propCount;
            closure.IncludeEquipmentProps = includeEquipment;
            closure.UseGeneratedProps = useGeneratedProps;
            closure.ShowMaintenanceSupportVehicle = showMaintenanceSupport;
            closure.ShowPoliceSupportVehicle = showPoliceSupport;
            closure.FullSegmentWorkZones = fullSegmentWorkZones;
            closure.ShowRoadDamageVisuals = showRoadDamageVisuals;
            closure.StagedOnlyProps = stagedOnly;
            closure.ShowTemporarySignals = showTemporarySignals;
            closure.AlternatingSignalPhase = alternatingSignalPhase;
            closure.AlternatingSharedSignalGo = alternatingSharedSignalGo;
            closure.VisualMergeStart = visualMergeStart;
            closure.VisualMergeEnd = visualMergeEnd;
        }

        private void RefreshSupportVehicles(ConstructionClosure closure, Setting setting, float now)
        {
            if (setting.ShowPoliceSupportVehicle)
                EnsureSupportEvent(closure);
            else
                RemoveSupportEvent(closure);

            if (setting.ShowConstructionSupportVehicle)
                RefreshMaintenanceSupport(closure);
            else
                RemoveMaintenanceSupport(closure);

            if (setting.ShowPoliceSupportVehicle)
                RefreshPoliceSupport(closure);
            else
                RemovePoliceSupport(closure);

            RefreshSupportEventTargets(closure, setting);
        }

        private void CaptureArrivedSupportVehicles(ConstructionClosure closure, Setting setting)
        {
            if (setting.ShowConstructionSupportVehicle &&
                closure.MaintenanceSupportRequest != Entity.Null &&
                !IsValidSupportVehicle(closure.MaintenanceSupportVehicle, true) &&
                HasArrivedSupportVehicle(closure.MaintenanceSupportRequest, closure.MaintenanceSupportTarget, true, out Entity maintenanceVehicle))
            {
                closure.MaintenanceSupportVehicle = maintenanceVehicle;
                closure.MaintenanceSupportArrived = true;
            }

            if (setting.ShowPoliceSupportVehicle &&
                closure.PoliceSupportRequest != Entity.Null &&
                !IsValidSupportVehicle(closure.PoliceSupportVehicle, false) &&
                HasArrivedSupportVehicle(closure.PoliceSupportRequest, closure.PoliceSupportSite, false, out Entity policeVehicle))
            {
                closure.PoliceSupportVehicle = policeVehicle;
                closure.PoliceSupportArrived = true;
            }
        }

        private void HoldArrivedSupportVehicles(ConstructionClosure closure, Setting setting)
        {
            if (!closure.WorkZoneActive)
                return;

            if (setting.ShowConstructionSupportVehicle && closure.MaintenanceSupportArrived)
                HoldMaintenanceSupportVehicle(closure);

            if (setting.ShowPoliceSupportVehicle && closure.PoliceSupportArrived)
                HoldPoliceSupportVehicle(closure, setting);
        }

        private void HoldMaintenanceSupportVehicle(ConstructionClosure closure)
        {
            if (!IsValidSupportVehicle(closure.MaintenanceSupportVehicle, true))
                return;

            closure.MaintenanceSupportTarget = GetMaintenanceSupportTarget(closure);
            if (closure.MaintenanceSupportTarget == Entity.Null || !EnsureMaintenanceSupportRequest(closure))
                return;

            if (!EntityManager.HasComponent<MaintenanceConsumer>(closure.MaintenanceSupportTarget))
                EntityManager.AddComponentData(closure.MaintenanceSupportTarget, new MaintenanceConsumer { m_Request = Entity.Null, m_DispatchIndex = 0 });
            MaintenanceConsumer consumer = EntityManager.GetComponentData<MaintenanceConsumer>(closure.MaintenanceSupportTarget);
            consumer.m_Request = closure.MaintenanceSupportRequest;
            EntityManager.SetComponentData(closure.MaintenanceSupportTarget, consumer);

            KeepRoadMaintenanceNeed(closure);
            PinSupportDispatch(closure.MaintenanceSupportVehicle, closure.MaintenanceSupportRequest);

            VehicleMaintenanceVehicle maintenance = EntityManager.GetComponentData<VehicleMaintenanceVehicle>(closure.MaintenanceSupportVehicle);
            maintenance.m_TargetRequest = closure.MaintenanceSupportRequest;
            maintenance.m_RequestCount = math.max(1, maintenance.m_RequestCount);
            maintenance.m_Maintained = 0;
            maintenance.m_MaintainEstimate = math.max(maintenance.m_MaintainEstimate, 2000);
            maintenance.m_State &= ~(VehicleMaintenanceVehicleFlags.Returning | VehicleMaintenanceVehicleFlags.Full | VehicleMaintenanceVehicleFlags.EstimatedFull);
            maintenance.m_State |= VehicleMaintenanceVehicleFlags.EdgeTarget | VehicleMaintenanceVehicleFlags.TryWork | VehicleMaintenanceVehicleFlags.Working;
            EntityManager.SetComponentData(closure.MaintenanceSupportVehicle, maintenance);

            if (EntityManager.HasComponent<VehicleCar>(closure.MaintenanceSupportVehicle))
            {
                VehicleCar car = EntityManager.GetComponentData<VehicleCar>(closure.MaintenanceSupportVehicle);
                car.m_Flags |= VehicleCarFlags.Warning | VehicleCarFlags.Working | VehicleCarFlags.StayOnRoad | VehicleCarFlags.UsePublicTransportLanes;
                EntityManager.SetComponentData(closure.MaintenanceSupportVehicle, car);
            }

            SetVehicleTarget(closure.MaintenanceSupportVehicle, closure.MaintenanceSupportTarget);
            StopSupportVehicle(closure.MaintenanceSupportVehicle);
        }

        private void HoldPoliceSupportVehicle(ConstructionClosure closure, Setting setting)
        {
            if (!IsValidSupportVehicle(closure.PoliceSupportVehicle, false))
                return;

            if (!EnsurePoliceSupportRequest(closure))
                return;

            RefreshSupportEventTargets(closure, setting);
            PinSupportDispatch(closure.PoliceSupportVehicle, closure.PoliceSupportRequest);

            VehiclePoliceCar police = EntityManager.GetComponentData<VehiclePoliceCar>(closure.PoliceSupportVehicle);
            police.m_TargetRequest = closure.PoliceSupportRequest;
            police.m_RequestCount = math.max(1, police.m_RequestCount);
            police.m_EstimatedShift = math.max(police.m_EstimatedShift, 3600u);
            police.m_State &= ~(VehiclePoliceCarFlags.Returning | VehiclePoliceCarFlags.Cancelled | VehiclePoliceCarFlags.ShiftEnded);
            police.m_State |= VehiclePoliceCarFlags.AccidentTarget | VehiclePoliceCarFlags.AtTarget;
            EntityManager.SetComponentData(closure.PoliceSupportVehicle, police);

            if (EntityManager.HasComponent<VehicleCar>(closure.PoliceSupportVehicle))
            {
                VehicleCar car = EntityManager.GetComponentData<VehicleCar>(closure.PoliceSupportVehicle);
                car.m_Flags |= VehicleCarFlags.Emergency | VehicleCarFlags.StayOnRoad | VehicleCarFlags.UsePublicTransportLanes | VehicleCarFlags.Warning;
                EntityManager.SetComponentData(closure.PoliceSupportVehicle, car);
            }

            SetVehicleTarget(closure.PoliceSupportVehicle, closure.PoliceSupportSite);
            StopSupportVehicle(closure.PoliceSupportVehicle);
        }

        private bool EnsureMaintenanceSupportRequest(ConstructionClosure closure)
        {
            if (closure.MaintenanceSupportTarget == Entity.Null || !EntityManager.Exists(closure.MaintenanceSupportTarget))
                return false;

            if (closure.MaintenanceSupportRequest != Entity.Null &&
                EntityManager.Exists(closure.MaintenanceSupportRequest) &&
                EntityManager.HasComponent<MaintenanceRequest>(closure.MaintenanceSupportRequest))
            {
                return true;
            }

            Entity request = EntityManager.CreateEntity();
            EntityManager.AddComponentData(request, new ServiceRequest(false));
            EntityManager.AddComponentData(request, new MaintenanceRequest(closure.MaintenanceSupportTarget, 100));
            EntityManager.AddComponentData(request, new RequestGroup(32u));
            closure.MaintenanceSupportRequest = request;
            closure.MaintenanceSupportRequested = true;
            return true;
        }

        private bool EnsurePoliceSupportRequest(ConstructionClosure closure)
        {
            if (closure.PoliceSupportSite == Entity.Null || !EntityManager.Exists(closure.PoliceSupportSite))
                return false;

            if (closure.PoliceSupportRequest != Entity.Null &&
                EntityManager.Exists(closure.PoliceSupportRequest) &&
                EntityManager.HasComponent<PoliceEmergencyRequest>(closure.PoliceSupportRequest))
            {
                return true;
            }

            float now = UnityEngine.Time.time;
            if (now < closure.NextPoliceSupportRequestTime)
                return false;

            if (!IsValidSupportVehicle(closure.PoliceSupportVehicle, false) &&
                CountActivePoliceSupportRequests(closure) >= kMaxActivePoliceSupportRequests)
            {
                return false;
            }

            Entity request = EntityManager.CreateEntity();
            EntityManager.AddComponentData(request, new ServiceRequest(false));
            EntityManager.AddComponentData(request, new PoliceEmergencyRequest(closure.PoliceSupportSite, closure.PoliceSupportSite, 25f, PolicePurpose.Emergency));
            EntityManager.AddComponentData(request, new RequestGroup(4u));
            closure.PoliceSupportRequest = request;
            closure.NextPoliceSupportRequestTime = now + kPoliceSupportRetryDelaySeconds;

            AccidentSite site = EntityManager.HasComponent<AccidentSite>(closure.PoliceSupportSite)
                ? EntityManager.GetComponentData<AccidentSite>(closure.PoliceSupportSite)
                : new AccidentSite(closure.SupportEvent, AccidentSiteFlags.RequirePolice, m_SimulationSystem != null ? m_SimulationSystem.frameIndex : 0u);
            site.m_Event = closure.SupportEvent;
            site.m_Flags |= AccidentSiteFlags.RequirePolice;
            site.m_Flags &= ~AccidentSiteFlags.Secured;
            site.m_PoliceRequest = request;
            SetOrAddAccidentSite(closure.PoliceSupportSite, site);
            return true;
        }

        private bool IsValidSupportVehicle(Entity vehicle, bool maintenance)
        {
            if (vehicle == Entity.Null || !EntityManager.Exists(vehicle))
                return false;

            if (EntityManager.HasComponent<Deleted>(vehicle) || EntityManager.HasComponent<Temp>(vehicle))
                return false;

            return maintenance
                ? EntityManager.HasComponent<VehicleMaintenanceVehicle>(vehicle)
                : EntityManager.HasComponent<VehiclePoliceCar>(vehicle);
        }

        private void PinSupportDispatch(Entity vehicle, Entity request)
        {
            if (vehicle == Entity.Null || request == Entity.Null || !EntityManager.Exists(vehicle) || !EntityManager.Exists(request))
                return;

            DynamicBuffer<ServiceDispatch> dispatches = EntityManager.HasBuffer<ServiceDispatch>(vehicle)
                ? EntityManager.GetBuffer<ServiceDispatch>(vehicle)
                : EntityManager.AddBuffer<ServiceDispatch>(vehicle);

            dispatches.Clear();
            dispatches.Add(new ServiceDispatch(request));
        }

        private void SetVehicleTarget(Entity vehicle, Entity target)
        {
            if (vehicle == Entity.Null || target == Entity.Null || !EntityManager.Exists(vehicle))
                return;

            if (EntityManager.HasComponent<Target>(vehicle))
                EntityManager.SetComponentData(vehicle, new Target(target));
            else
                EntityManager.AddComponentData(vehicle, new Target(target));
        }

        private void StopSupportVehicle(Entity vehicle)
        {
            if (vehicle == Entity.Null || !EntityManager.Exists(vehicle))
                return;

            if (!EntityManager.HasComponent<ObjectStopped>(vehicle))
                EntityManager.AddComponent<ObjectStopped>(vehicle);

            if (!EntityManager.HasComponent<Updated>(vehicle))
                EntityManager.AddComponent<Updated>(vehicle);
        }

        private void ReleaseSupportVehicle(Entity vehicle, Entity request, bool maintenance)
        {
            if (vehicle == Entity.Null || !EntityManager.Exists(vehicle))
                return;

            if (EntityManager.HasBuffer<ServiceDispatch>(vehicle) && request != Entity.Null)
            {
                DynamicBuffer<ServiceDispatch> dispatches = EntityManager.GetBuffer<ServiceDispatch>(vehicle);
                for (int i = dispatches.Length - 1; i >= 0; i--)
                {
                    if (dispatches[i].m_Request == request)
                        dispatches.RemoveAt(i);
                }
            }

            if (EntityManager.HasComponent<ObjectStopped>(vehicle))
                EntityManager.RemoveComponent<ObjectStopped>(vehicle);

            if (maintenance && EntityManager.HasComponent<VehicleMaintenanceVehicle>(vehicle))
            {
                VehicleMaintenanceVehicle data = EntityManager.GetComponentData<VehicleMaintenanceVehicle>(vehicle);
                data.m_TargetRequest = Entity.Null;
                data.m_RequestCount = EntityManager.HasBuffer<ServiceDispatch>(vehicle) ? EntityManager.GetBuffer<ServiceDispatch>(vehicle).Length : 0;
                data.m_State &= ~(VehicleMaintenanceVehicleFlags.EdgeTarget | VehicleMaintenanceVehicleFlags.TransformTarget | VehicleMaintenanceVehicleFlags.TryWork | VehicleMaintenanceVehicleFlags.Working | VehicleMaintenanceVehicleFlags.ClearingDebris);
                EntityManager.SetComponentData(vehicle, data);
            }
            else if (!maintenance && EntityManager.HasComponent<VehiclePoliceCar>(vehicle))
            {
                VehiclePoliceCar data = EntityManager.GetComponentData<VehiclePoliceCar>(vehicle);
                data.m_TargetRequest = Entity.Null;
                data.m_RequestCount = EntityManager.HasBuffer<ServiceDispatch>(vehicle) ? EntityManager.GetBuffer<ServiceDispatch>(vehicle).Length : 0;
                data.m_State &= ~(VehiclePoliceCarFlags.AccidentTarget | VehiclePoliceCarFlags.AtTarget | VehiclePoliceCarFlags.Cancelled);
                EntityManager.SetComponentData(vehicle, data);
            }

            if (EntityManager.HasComponent<Target>(vehicle) &&
                (!EntityManager.HasBuffer<ServiceDispatch>(vehicle) || EntityManager.GetBuffer<ServiceDispatch>(vehicle).Length == 0))
            {
                EntityManager.RemoveComponent<Target>(vehicle);
            }

            if (!EntityManager.HasComponent<Updated>(vehicle))
                EntityManager.AddComponent<Updated>(vehicle);
        }

        private void RefreshMaintenanceSupport(ConstructionClosure closure)
        {
            if (closure.MaintenanceSupportRequest != Entity.Null &&
                (!EntityManager.Exists(closure.MaintenanceSupportRequest) ||
                 !EntityManager.HasComponent<MaintenanceRequest>(closure.MaintenanceSupportRequest)))
            {
                closure.MaintenanceSupportRequest = Entity.Null;
                closure.MaintenanceSupportRequested = false;
                closure.MaintenanceSupportArrived = false;
            }

            closure.MaintenanceSupportTarget = GetMaintenanceSupportTarget(closure);
            if (closure.MaintenanceSupportTarget == Entity.Null)
                return;

            if (closure.MaintenanceSupportTarget == closure.Edge)
            {
                EnsureRoadMaintenanceConsumer(closure);
                KeepRoadMaintenanceNeed(closure);
            }
            else
            {
                UpdateMaintenanceSupportTargetTransform(closure.MaintenanceSupportTarget, closure);
                SetSupportPrefabRef(closure.MaintenanceSupportTarget, closure);
                KeepRoadMaintenanceNeed(closure);
            }

            if (!EntityManager.HasComponent<MaintenanceConsumer>(closure.MaintenanceSupportTarget))
                EntityManager.AddComponentData(closure.MaintenanceSupportTarget, new MaintenanceConsumer { m_Request = Entity.Null, m_DispatchIndex = 0 });

            MaintenanceConsumer consumer = EntityManager.GetComponentData<MaintenanceConsumer>(closure.MaintenanceSupportTarget);

            if (closure.MaintenanceSupportRequest != Entity.Null)
            {
                consumer.m_Request = closure.MaintenanceSupportRequest;
                EntityManager.SetComponentData(closure.MaintenanceSupportTarget, consumer);
                return;
            }

            if (!HasAvailableMaintenanceSupport())
            {
                consumer.m_Request = Entity.Null;
                EntityManager.SetComponentData(closure.MaintenanceSupportTarget, consumer);
                return;
            }

            Entity request = EntityManager.CreateEntity();
            EntityManager.AddComponentData(request, new ServiceRequest(false));
            EntityManager.AddComponentData(request, new MaintenanceRequest(closure.MaintenanceSupportTarget, 100));
            EntityManager.AddComponentData(request, new RequestGroup(32u));
            closure.MaintenanceSupportRequest = request;
            closure.MaintenanceSupportRequested = true;
            consumer.m_Request = request;
            EntityManager.SetComponentData(closure.MaintenanceSupportTarget, consumer);
            Mod.log.Info($"Road construction requested maintenance support vehicle for edge {closure.Edge.Index}");
        }

        private Entity GetMaintenanceSupportTarget(ConstructionClosure closure)
        {
            if (closure.Edge == Entity.Null || !EntityManager.Exists(closure.Edge))
                return Entity.Null;

            if (closure.MaintenanceSupportTarget != Entity.Null &&
                closure.MaintenanceSupportTarget != closure.Edge)
            {
                DestroySupportEntity(ref closure.MaintenanceSupportTarget);
            }

            closure.MaintenanceSupportTarget = closure.Edge;
            return closure.MaintenanceSupportTarget;
        }

        private void EnsureRoadMaintenanceConsumer(ConstructionClosure closure)
        {
            if (closure.Edge == Entity.Null || !EntityManager.Exists(closure.Edge))
                return;

            if (!closure.MaintenanceConsumerCaptured)
            {
                closure.MaintenanceConsumerCaptured = true;
                closure.MaintenanceConsumerExisted = EntityManager.HasComponent<MaintenanceConsumer>(closure.Edge);
                if (closure.MaintenanceConsumerExisted)
                    closure.OriginalMaintenanceConsumer = EntityManager.GetComponentData<MaintenanceConsumer>(closure.Edge);
            }

            if (!EntityManager.HasComponent<MaintenanceConsumer>(closure.Edge))
                EntityManager.AddComponentData(closure.Edge, new MaintenanceConsumer { m_Request = Entity.Null, m_DispatchIndex = 0 });
        }

        private void KeepRoadMaintenanceNeed(ConstructionClosure closure)
        {
            const float constructionWear = 0.95f;

            if (closure.Edge != Entity.Null &&
                EntityManager.Exists(closure.Edge) &&
                EntityManager.HasComponent<NetCondition>(closure.Edge))
            {
                if (!closure.NetConditionCaptured)
                {
                    closure.NetConditionCaptured = true;
                    closure.OriginalNetCondition = EntityManager.GetComponentData<NetCondition>(closure.Edge);
                }

                NetCondition condition = EntityManager.GetComponentData<NetCondition>(closure.Edge);
                condition.m_Wear = math.max(condition.m_Wear, new float2(constructionWear, constructionWear));
                EntityManager.SetComponentData(closure.Edge, condition);
            }

            if (closure.MaintenanceSupportTarget != Entity.Null &&
                closure.MaintenanceSupportTarget != closure.Edge &&
                EntityManager.Exists(closure.MaintenanceSupportTarget) &&
                EntityManager.HasComponent<NetCondition>(closure.MaintenanceSupportTarget))
            {
                NetCondition targetCondition = EntityManager.GetComponentData<NetCondition>(closure.MaintenanceSupportTarget);
                targetCondition.m_Wear = new float2(constructionWear, constructionWear);
                EntityManager.SetComponentData(closure.MaintenanceSupportTarget, targetCondition);
            }

            for (int i = 0; i < closure.Lanes.Count; i++)
            {
                Entity lane = closure.Lanes[i].Lane;
                if (!EntityManager.Exists(lane) || !EntityManager.HasComponent<LaneCondition>(lane))
                    continue;

                if (!ContainsLaneConditionSnapshot(closure.MaintenanceLaneConditions, lane))
                    closure.MaintenanceLaneConditions.Add(new LaneConditionSnapshot(lane, EntityManager.GetComponentData<LaneCondition>(lane)));

                LaneCondition laneCondition = EntityManager.GetComponentData<LaneCondition>(lane);
                laneCondition.m_Wear = math.max(laneCondition.m_Wear, constructionWear);
                EntityManager.SetComponentData(lane, laneCondition);
            }
        }

        private void RefreshPoliceSupport(ConstructionClosure closure)
        {
            if (closure.PoliceSupportRequest != Entity.Null &&
                (!EntityManager.Exists(closure.PoliceSupportRequest) ||
                 !EntityManager.HasComponent<PoliceEmergencyRequest>(closure.PoliceSupportRequest)))
            {
                closure.PoliceSupportRequest = Entity.Null;
            }

            if (closure.PoliceSupportSite == Entity.Null || !EntityManager.Exists(closure.PoliceSupportSite))
                closure.PoliceSupportSite = CreatePoliceSupportSite(closure);
            else
                UpdateSupportTargetTransform(closure.PoliceSupportSite, closure, 0.24f);

            if (closure.PoliceSupportSite == Entity.Null)
                return;

            SetSupportPrefabRef(closure.PoliceSupportSite, closure);

            AccidentSite site = EntityManager.HasComponent<AccidentSite>(closure.PoliceSupportSite)
                ? EntityManager.GetComponentData<AccidentSite>(closure.PoliceSupportSite)
                : new AccidentSite(Entity.Null, AccidentSiteFlags.RequirePolice, m_SimulationSystem != null ? m_SimulationSystem.frameIndex : 0u);

            site.m_Event = closure.SupportEvent;
            site.m_Flags |= AccidentSiteFlags.RequirePolice;
            site.m_Flags &= ~AccidentSiteFlags.Secured;
            site.m_CreationFrame = m_SimulationSystem != null ? m_SimulationSystem.frameIndex : site.m_CreationFrame;

            if (closure.PoliceSupportRequest != Entity.Null &&
                EntityManager.Exists(closure.PoliceSupportRequest) &&
                EntityManager.HasComponent<PoliceEmergencyRequest>(closure.PoliceSupportRequest))
            {
                site.m_PoliceRequest = closure.PoliceSupportRequest;
                SetOrAddAccidentSite(closure.PoliceSupportSite, site);
                return;
            }

            if (!HasAvailablePoliceSupport())
            {
                site.m_PoliceRequest = Entity.Null;
                SetOrAddAccidentSite(closure.PoliceSupportSite, site);
                return;
            }

            Entity request = EntityManager.CreateEntity();
            EntityManager.AddComponentData(request, new ServiceRequest(false));
            EntityManager.AddComponentData(request, new PoliceEmergencyRequest(closure.PoliceSupportSite, closure.PoliceSupportSite, 2f, PolicePurpose.Emergency));
            EntityManager.AddComponentData(request, new RequestGroup(4u));
            closure.PoliceSupportRequest = request;
            site.m_PoliceRequest = request;
            SetOrAddAccidentSite(closure.PoliceSupportSite, site);
        }

        private int CountActivePoliceSupportRequests(ConstructionClosure exclude)
        {
            int count = 0;
            for (int i = 0; i < m_Closures.Count; i++)
            {
                ConstructionClosure closure = m_Closures[i];
                if (ReferenceEquals(closure, exclude))
                    continue;

                bool hasRequest = closure.PoliceSupportRequest != Entity.Null &&
                                  EntityManager.Exists(closure.PoliceSupportRequest) &&
                                  EntityManager.HasComponent<PoliceEmergencyRequest>(closure.PoliceSupportRequest);
                if (hasRequest || IsValidSupportVehicle(closure.PoliceSupportVehicle, false))
                    count++;
            }

            return count;
        }

        private Entity CreateMaintenanceSupportTarget(ConstructionClosure closure)
        {
            if (closure.Edge == Entity.Null || !EntityManager.Exists(closure.Edge))
                return Entity.Null;

            return closure.Edge;
        }

        private Entity CreatePoliceSupportSite(ConstructionClosure closure)
        {
            if (closure.Lanes.Count == 0)
                return Entity.Null;

            Entity site = EntityManager.CreateEntity();
            UpdateSupportTargetTransform(site, closure, 0.24f);
            SetSupportPrefabRef(site, closure);
            SetOrAddAccidentSite(site, new AccidentSite(closure.SupportEvent, AccidentSiteFlags.RequirePolice, m_SimulationSystem != null ? m_SimulationSystem.frameIndex : 0u));
            if (!EntityManager.HasComponent<Updated>(site))
                EntityManager.AddComponent<Updated>(site);
            return site;
        }

        private void EnsureSupportEvent(ConstructionClosure closure)
        {
            if (closure.SupportEvent != Entity.Null && EntityManager.Exists(closure.SupportEvent))
                return;

            closure.SupportEvent = EntityManager.CreateEntity();
            EntityManager.AddComponentData(closure.SupportEvent, new GameEvent());
            EntityManager.AddBuffer<TargetElement>(closure.SupportEvent);
        }

        private void RefreshSupportEventTargets(ConstructionClosure closure, Setting setting)
        {
            bool useEvent = setting.ShowPoliceSupportVehicle &&
                            closure.SupportEvent != Entity.Null &&
                            EntityManager.Exists(closure.SupportEvent);

            if (!useEvent)
            {
                RemoveSupportAccidentLink(closure.PoliceSupportSite);
                return;
            }

            DynamicBuffer<TargetElement> targets = EntityManager.HasComponent<TargetElement>(closure.SupportEvent)
                ? EntityManager.GetBuffer<TargetElement>(closure.SupportEvent)
                : EntityManager.AddBuffer<TargetElement>(closure.SupportEvent);

            targets.Clear();

            uint frame = m_SimulationSystem != null ? m_SimulationSystem.frameIndex : 0u;
            if (closure.PoliceSupportSite != Entity.Null && EntityManager.Exists(closure.PoliceSupportSite))
            {
                targets.Add(new TargetElement(closure.PoliceSupportSite));
                SetOrAddInvolvedInAccident(closure.PoliceSupportSite, new InvolvedInAccident(closure.SupportEvent, 25f, frame));

                AccidentSite site = EntityManager.HasComponent<AccidentSite>(closure.PoliceSupportSite)
                    ? EntityManager.GetComponentData<AccidentSite>(closure.PoliceSupportSite)
                    : new AccidentSite(closure.SupportEvent, AccidentSiteFlags.RequirePolice, frame);
                site.m_Event = closure.SupportEvent;
                site.m_Flags |= AccidentSiteFlags.RequirePolice;
                site.m_Flags &= ~AccidentSiteFlags.Secured;
                site.m_CreationFrame = frame;
                if (closure.PoliceSupportRequest != Entity.Null &&
                    EntityManager.Exists(closure.PoliceSupportRequest) &&
                    EntityManager.HasComponent<PoliceEmergencyRequest>(closure.PoliceSupportRequest))
                {
                    site.m_PoliceRequest = closure.PoliceSupportRequest;
                }
                SetOrAddAccidentSite(closure.PoliceSupportSite, site);
            }

        }

        private void EnsureMaintenanceHoldEvent(ConstructionClosure closure)
        {
            if (closure.MaintenanceHoldEvent != Entity.Null && EntityManager.Exists(closure.MaintenanceHoldEvent))
                return;

            closure.MaintenanceHoldEvent = EntityManager.CreateEntity();
            EntityManager.AddComponentData(closure.MaintenanceHoldEvent, new GameEvent());
            EntityManager.AddBuffer<TargetElement>(closure.MaintenanceHoldEvent);
        }

        private void RefreshMaintenanceHoldTarget(ConstructionClosure closure)
        {
            RefreshMaintenanceHoldTarget(closure, closure.MaintenanceSupportTarget);
        }

        private void RefreshMaintenanceHoldTarget(ConstructionClosure closure, Entity target)
        {
            if (target == Entity.Null || !EntityManager.Exists(target))
                return;

            EnsureMaintenanceHoldEvent(closure);
            if (closure.MaintenanceHoldEvent == Entity.Null || !EntityManager.Exists(closure.MaintenanceHoldEvent))
                return;

            DynamicBuffer<TargetElement> targets = EntityManager.HasComponent<TargetElement>(closure.MaintenanceHoldEvent)
                ? EntityManager.GetBuffer<TargetElement>(closure.MaintenanceHoldEvent)
                : EntityManager.AddBuffer<TargetElement>(closure.MaintenanceHoldEvent);

            targets.Clear();
            targets.Add(new TargetElement(target));

            uint frame = m_SimulationSystem != null ? m_SimulationSystem.frameIndex : 0u;
            SetOrAddInvolvedInAccident(target, new InvolvedInAccident(closure.MaintenanceHoldEvent, 2f, frame));

            AccidentSite site = EntityManager.HasComponent<AccidentSite>(target)
                ? EntityManager.GetComponentData<AccidentSite>(target)
                : new AccidentSite(closure.MaintenanceHoldEvent, (AccidentSiteFlags)0, frame);
            site.m_Event = closure.MaintenanceHoldEvent;
            site.m_Flags &= ~AccidentSiteFlags.Secured;
            site.m_CreationFrame = frame;
            SetOrAddAccidentSite(target, site);
        }

        private void SetSupportPrefabRef(Entity entity, ConstructionClosure closure)
        {
            if (entity == Entity.Null || !EntityManager.Exists(entity))
                return;

            if (closure.Edge == Entity.Null ||
                !EntityManager.Exists(closure.Edge) ||
                !EntityManager.HasComponent<PrefabRef>(closure.Edge))
            {
                return;
            }

            PrefabRef prefabRef = EntityManager.GetComponentData<PrefabRef>(closure.Edge);
            if (prefabRef.m_Prefab == Entity.Null)
                return;

            if (EntityManager.HasComponent<PrefabRef>(entity))
                EntityManager.SetComponentData(entity, prefabRef);
            else
                EntityManager.AddComponentData(entity, prefabRef);
        }

        private void SetOrAddInvolvedInAccident(Entity entity, InvolvedInAccident involved)
        {
            if (entity == Entity.Null || !EntityManager.Exists(entity))
                return;

            if (EntityManager.HasComponent<InvolvedInAccident>(entity))
                EntityManager.SetComponentData(entity, involved);
            else
                EntityManager.AddComponentData(entity, involved);
        }

        private void RemoveSupportAccidentLink(Entity entity)
        {
            if (entity != Entity.Null && EntityManager.Exists(entity) && EntityManager.HasComponent<InvolvedInAccident>(entity))
                EntityManager.RemoveComponent<InvolvedInAccident>(entity);
        }

        private void UpdateSupportTargetTransform(Entity target, ConstructionClosure closure, float t)
        {
            if (target == Entity.Null || !EntityManager.Exists(target) || closure.Lanes.Count == 0)
                return;

            LaneSnapshot lane = closure.Lanes[0];
            float3 position = SampleCurve(lane.Curve, math.clamp(t, 0.05f, 0.95f));
            position.y += 0.05f;
            ObjectTransform transform = new ObjectTransform(position, GetRotationFromForward(GetCurveForward(lane.Curve, t)));
            if (EntityManager.HasComponent<ObjectTransform>(target))
                EntityManager.SetComponentData(target, transform);
            else
                EntityManager.AddComponentData(target, transform);
        }

        private void UpdateMaintenanceSupportTargetTransform(Entity target, ConstructionClosure closure)
        {
            if (target == Entity.Null || !EntityManager.Exists(target) || closure.Lanes.Count == 0)
                return;

            const float maintenanceT = 0.12f;
            LaneSnapshot lane = closure.Lanes[0];
            float3 forward = GetCurveForward(lane.Curve, maintenanceT);
            float3 position = SampleCurve(lane.Curve, maintenanceT);
            position += GetCurveRight(forward) * (GetClosureSide(lane) * 1.25f);
            position.y += 0.05f;

            ObjectTransform transform = new ObjectTransform(position, GetRotationFromForward(forward));
            if (EntityManager.HasComponent<ObjectTransform>(target))
                EntityManager.SetComponentData(target, transform);
            else
                EntityManager.AddComponentData(target, transform);
        }

        private void SetOrAddAccidentSite(Entity entity, AccidentSite site)
        {
            if (EntityManager.HasComponent<AccidentSite>(entity))
                EntityManager.SetComponentData(entity, site);
            else
                EntityManager.AddComponentData(entity, site);
        }

        private void RemoveSupportVehicles(ConstructionClosure closure)
        {
            RemoveMaintenanceSupport(closure);
            RemovePoliceSupport(closure);
        }

        private void RemoveMaintenanceSupport(ConstructionClosure closure)
        {
            RemoveSupportAccidentLink(closure.MaintenanceSupportTarget);
            ReleaseSupportVehicle(closure.MaintenanceSupportVehicle, closure.MaintenanceSupportRequest, true);
            closure.MaintenanceSupportVehicle = Entity.Null;
            DestroySupportEntity(ref closure.MaintenanceSupportRequest);
            DestroySupportEntity(ref closure.MaintenanceHoldEvent);
            RestoreMaintenanceRoadTarget(closure);
            closure.MaintenanceSupportRequested = false;
            closure.MaintenanceSupportArrived = false;

            if (closure.MaintenanceSupportTarget != closure.Edge)
                DestroySupportEntity(ref closure.MaintenanceSupportTarget);
            else
                closure.MaintenanceSupportTarget = Entity.Null;
        }

        private void RemovePoliceSupport(ConstructionClosure closure)
        {
            RemoveSupportAccidentLink(closure.PoliceSupportSite);
            ReleaseSupportVehicle(closure.PoliceSupportVehicle, closure.PoliceSupportRequest, false);
            closure.PoliceSupportVehicle = Entity.Null;
            DestroySupportEntity(ref closure.PoliceSupportRequest);
            DestroySupportEntity(ref closure.PoliceSupportSite);
            closure.PoliceSupportArrived = false;
            closure.NextPoliceSupportRequestTime = 0f;
            RemoveSupportEvent(closure);
        }

        private void RemoveSupportEvent(ConstructionClosure closure)
        {
            RemoveSupportAccidentLink(closure.MaintenanceSupportTarget);
            RemoveSupportAccidentLink(closure.PoliceSupportSite);
            DestroySupportEntity(ref closure.SupportEvent);
        }

        private void RestoreMaintenanceRoadTarget(ConstructionClosure closure)
        {
            for (int i = 0; i < closure.MaintenanceLaneConditions.Count; i++)
            {
                LaneConditionSnapshot snapshot = closure.MaintenanceLaneConditions[i];
                if (EntityManager.Exists(snapshot.Lane) && EntityManager.HasComponent<LaneCondition>(snapshot.Lane))
                    EntityManager.SetComponentData(snapshot.Lane, snapshot.OriginalCondition);
            }
            closure.MaintenanceLaneConditions.Clear();

            if (closure.NetConditionCaptured &&
                closure.Edge != Entity.Null &&
                EntityManager.Exists(closure.Edge) &&
                EntityManager.HasComponent<NetCondition>(closure.Edge))
            {
                EntityManager.SetComponentData(closure.Edge, closure.OriginalNetCondition);
            }
            closure.NetConditionCaptured = false;

            if (closure.MaintenanceConsumerCaptured &&
                closure.Edge != Entity.Null &&
                EntityManager.Exists(closure.Edge))
            {
                if (closure.MaintenanceConsumerExisted)
                    EntityManager.SetComponentData(closure.Edge, closure.OriginalMaintenanceConsumer);
                else if (EntityManager.HasComponent<MaintenanceConsumer>(closure.Edge))
                    EntityManager.RemoveComponent<MaintenanceConsumer>(closure.Edge);
            }

            closure.MaintenanceConsumerCaptured = false;
            closure.MaintenanceConsumerExisted = false;
        }

        private void DestroySupportEntity(ref Entity entity)
        {
            if (entity != Entity.Null && EntityManager.Exists(entity))
                EntityManager.DestroyEntity(entity);
            entity = Entity.Null;
        }

        private void SpawnConstructionProps(ConstructionClosure closure, int propCount, bool includeEquipment, bool useGeneratedProps, bool showMaintenanceSupport, bool showPoliceSupport, bool fullSegmentWorkZones, bool showRoadDamageVisuals, bool showTrafficControlProps, bool showTemporarySignals, bool alternatingSignalPhase, bool alternatingSharedSignalGo, bool visualMergeStart, bool visualMergeEnd)
        {
            if (useGeneratedProps)
            {
                SpawnGeneratedConstructionProps(closure, propCount, showMaintenanceSupport, showPoliceSupport, fullSegmentWorkZones, showRoadDamageVisuals, showTrafficControlProps, showTemporarySignals, alternatingSignalPhase, alternatingSharedSignalGo, visualMergeStart, visualMergeEnd);
                return;
            }

            ResolvePropPrefabs();

            if (closure.Lanes.Count == 0 || !showTrafficControlProps)
                return;

            int smallPrefabCount = m_BarrierPrefabs.Count + m_ConePrefabs.Count + m_SignPrefabs.Count;
            if (smallPrefabCount == 0)
            {
                if (!m_LoggedMissingPropPrefabs)
                {
                    Mod.log.Warn("No matching static construction prop prefabs were found. Lane closures still work, but the work-zone props will not appear.");
                    m_LoggedMissingPropPrefabs = true;
                }

                return;
            }

            LaneSnapshot lane = closure.Lanes[0];
            float3 forward = GetCurveForward(lane.Curve);
            float3 right = GetCurveRight(forward);
            quaternion roadRotation = GetRotationFromForward(forward);

            for (int i = 0; i < propCount; i++)
            {
                float t = propCount == 1
                    ? 0.5f
                    : math.lerp(fullSegmentWorkZones ? 0.04f : 0.12f, fullSegmentWorkZones ? 0.96f : 0.88f, (float)i / (propCount - 1));
                PropPlacement placement = SelectWorkZoneProp(i, propCount);
                if (placement.Prefab == Entity.Null)
                    continue;

                float3 position = SampleCurve(lane.Curve, t);
                position.y += 0.05f;
                quaternion rotation = placement.RotateAcrossLane
                    ? math.mul(roadRotation, quaternion.RotateY(math.radians(90f)))
                    : roadRotation;

                Entity prop = CreateConstructionProp(placement.Prefab, position, rotation);
                if (prop != Entity.Null)
                    closure.Props.Add(prop);
            }

            if (showMaintenanceSupport && m_EquipmentPrefabs.Count != 0)
            {
                Entity prefab = PickPrefab(m_EquipmentPrefabs);
                float3 position = SampleCurve(lane.Curve, 0.65f) + right * 0.4f;
                position.y += 0.05f;
                Entity prop = CreateConstructionProp(prefab, position, roadRotation);
                if (prop != Entity.Null)
                    closure.Props.Add(prop);
            }
        }

        private void SpawnGeneratedConstructionProps(ConstructionClosure closure, int propCount, bool showMaintenanceSupport, bool showPoliceSupport, bool fullSegmentWorkZones, bool showRoadDamageVisuals, bool showTrafficControlProps, bool showTemporarySignals, bool alternatingSignalPhase, bool alternatingSharedSignalGo, bool visualMergeStart, bool visualMergeEnd)
        {
            if (closure.Lanes.Count == 0)
                return;

            LaneSnapshot lane = closure.Lanes[0];
            float laneHalfWidth = 1.65f;
            float lineSide = GetClosureSide(lane);
            float lineOffset = laneHalfWidth * 0.46f;
            float outerOffset = -laneHalfWidth * 0.30f;
            float laneLength = math.max(1f, lane.Curve.m_Length);
            visualMergeStart &= fullSegmentWorkZones;
            visualMergeEnd &= fullSegmentWorkZones;
            float startT;
            float endT;
            if (fullSegmentWorkZones)
            {
                startT = visualMergeStart ? 0.012f : 0.035f;
                endT = visualMergeEnd ? 0.988f : 0.965f;
            }
            else
            {
                float visualLength = math.clamp(laneLength * 0.55f, 35f, 90f);
                float halfT = math.min(0.42f, (visualLength / laneLength) * 0.5f);
                startT = math.clamp(0.5f - halfT, 0.05f, 0.78f);
                endT = math.clamp(0.5f + halfT, startT + 0.08f, 0.95f);
            }

            bool drawStartTaper = !visualMergeStart;
            bool drawEndBarrier = !visualMergeEnd;
            bool signalMergeStart = visualMergeStart && HasSignalMergeNeighbor(closure, lane, true);
            bool signalMergeEnd = visualMergeEnd && HasSignalMergeNeighbor(closure, lane, false);
            float taperMeters = drawStartTaper ? (fullSegmentWorkZones ? math.clamp(laneLength * 0.18f, 18f, 55f) : math.max(12f, laneLength * 0.18f)) : 0f;
            float taperEndT = drawStartTaper ? math.clamp(startT + taperMeters / laneLength, startT + 0.08f, endT - 0.12f) : startT;
            int targetCones = fullSegmentWorkZones ? math.max(propCount, (int)math.ceil(laneLength / 8.5f)) : propCount;
            int coneCount = math.clamp(math.max(7, targetCones), 7, 36);
            int taperPairs = drawStartTaper ? math.clamp((int)math.ceil(taperMeters / 7f), 3, 8) : 0;
            int straightCones = math.max(4, coneCount - taperPairs);

            float workT = math.lerp(taperEndT, endT, 0.45f);
            Quaternion workRotation = GetUnityRotationFromCurve(lane.Curve, workT);
            Quaternion acrossRotation = workRotation * Quaternion.Euler(0f, 90f, 0f);

            if (showTrafficControlProps)
            {
                if (drawStartTaper)
                {
                    for (int i = 0; i < taperPairs; i++)
                    {
                        float normalized = taperPairs == 1 ? 1f : (float)i / (taperPairs - 1);
                        float t = math.lerp(startT + 0.025f, taperEndT, normalized);
                        float insideOffset = math.lerp(outerOffset, lineOffset, normalized);
                        float centerOffset = math.lerp(0f, lineOffset, normalized);
                        AddGeneratedCone(closure, lane.Curve, t, lineSide, insideOffset);

                        if (i != taperPairs - 1)
                            AddGeneratedCone(closure, lane.Curve, t + 0.012f, lineSide, centerOffset);
                    }
                }

                float straightStartT = drawStartTaper ? taperEndT + 0.025f : startT + 0.018f;
                float straightEndT = visualMergeEnd ? endT - 0.012f : endT - 0.03f;
                for (int i = 0; i < straightCones; i++)
                {
                    float normalized = straightCones == 1 ? 0.5f : (float)i / (straightCones - 1);
                    float t = math.lerp(straightStartT, straightEndT, normalized);
                    AddGeneratedCone(closure, lane.Curve, t, lineSide, lineOffset);
                }

                if (drawStartTaper)
                {
                    float3 startBarrierPosition = GetLaneOffsetPosition(lane.Curve, math.lerp(startT, taperEndT, 0.12f), lineSide, outerOffset * 0.45f);
                    startBarrierPosition.y += 0.08f;
                    GameObject startBarrier = CreateGeneratedBarricade(startBarrierPosition, acrossRotation);
                    if (startBarrier != null)
                        closure.VisualProps.Add(startBarrier);

                    float3 signPosition = GetLaneOffsetPosition(lane.Curve, math.lerp(startT, taperEndT, 0.33f), lineSide, outerOffset - 0.75f);
                    signPosition.y += 0.05f;
                    GameObject sign = CreateGeneratedWorkSign(signPosition, GetUnityRotationFromCurve(lane.Curve, math.lerp(startT, taperEndT, 0.33f)));
                    if (sign != null)
                        closure.VisualProps.Add(sign);
                }

                if (drawEndBarrier)
                {
                    float3 endBarrierPosition = GetLaneOffsetPosition(lane.Curve, math.clamp(endT - 0.025f, taperEndT, endT), lineSide, lineOffset * 0.62f);
                    endBarrierPosition.y += 0.08f;
                    GameObject endBarrier = CreateGeneratedBarricade(endBarrierPosition, acrossRotation);
                    if (endBarrier != null)
                        closure.VisualProps.Add(endBarrier);
                }

                if (showTemporarySignals)
                {
                    if (!signalMergeStart)
                    {
                        float3 signalStartPosition = GetLaneOffsetPosition(lane.Curve, math.clamp(startT + 0.012f, 0.02f, 0.20f), lineSide, outerOffset - 1.05f);
                        signalStartPosition.y += 0.05f;
                        Entity startSignal = CreateTemporaryTrafficLightProp(signalStartPosition, GetUnityRotationFromCurve(lane.Curve, startT), alternatingSignalPhase);
                        if (startSignal != Entity.Null)
                            closure.Props.Add(startSignal);
                    }

                    if (!signalMergeEnd)
                    {
                        float3 signalEndPosition = GetLaneOffsetPosition(lane.Curve, math.clamp(endT - 0.012f, 0.80f, 0.98f), lineSide, lineOffset + 0.95f);
                        signalEndPosition.y += 0.05f;
                        Entity endSignal = CreateTemporaryTrafficLightProp(signalEndPosition, GetUnityRotationFromCurve(lane.Curve, endT) * Quaternion.Euler(0f, 180f, 0f), alternatingSharedSignalGo);
                        if (endSignal != Entity.Null)
                            closure.Props.Add(endSignal);
                    }
                }
            }

            if (showRoadDamageVisuals)
            {
                int patchCount = fullSegmentWorkZones ? math.clamp((int)math.ceil(laneLength / 45f), 2, 6) : 2;
                for (int i = 0; i < patchCount; i++)
                {
                    float normalized = patchCount == 1 ? 0.5f : (float)i / (patchCount - 1);
                    float patchT = math.lerp(taperEndT + 0.08f, endT - 0.08f, normalized);
                    float patchLength = math.clamp(laneLength / (patchCount + 2), 7f, 18f);
                    float3 patchPosition = GetLaneOffsetPosition(lane.Curve, patchT, lineSide, 0f);
                    patchPosition.y += 0.018f;
                    GameObject patch = CreateGeneratedRoadPatch(patchPosition, GetUnityRotationFromCurve(lane.Curve, patchT), 1.8f, patchLength);
                    if (patch != null)
                        closure.VisualProps.Add(patch);
                }
            }

            if (showPoliceSupport)
            {
                float policeT = math.lerp(startT, taperEndT, 0.35f);
                float3 policePosition = GetLaneOffsetPosition(lane.Curve, policeT, lineSide, outerOffset * 0.2f);
                policePosition.y += 0.20f;
                GameObject police = CreateGeneratedPoliceVehicle(policePosition, GetUnityRotationFromCurve(lane.Curve, policeT));
                if (police != null)
                    closure.VisualProps.Add(police);
            }

            if (showMaintenanceSupport)
            {
                float3 equipmentPosition = SampleCurve(lane.Curve, workT);
                equipmentPosition.y += 0.22f;
                GameObject equipment = CreateGeneratedMaintenanceTruck(equipmentPosition, workRotation);
                if (equipment != null)
                    closure.VisualProps.Add(equipment);
            }
        }

        private void RemoveConstructionProps(ConstructionClosure closure)
        {
            for (int i = 0; i < closure.Props.Count; i++)
            {
                Entity prop = closure.Props[i];
                if (!EntityManager.Exists(prop))
                    continue;

                if (!EntityManager.HasComponent<Deleted>(prop))
                    EntityManager.AddComponent<Deleted>(prop);
                if (!EntityManager.HasComponent<Updated>(prop))
                    EntityManager.AddComponent<Updated>(prop);
            }

            closure.Props.Clear();
            for (int i = 0; i < closure.VisualProps.Count; i++)
            {
                if (closure.VisualProps[i] != null)
                    UnityEngine.Object.Destroy(closure.VisualProps[i]);
            }

            closure.VisualProps.Clear();
            closure.PropCount = 0;
            closure.IncludeEquipmentProps = false;
            closure.UseGeneratedProps = false;
            closure.ShowMaintenanceSupportVehicle = false;
            closure.ShowPoliceSupportVehicle = false;
            closure.FullSegmentWorkZones = false;
            closure.ShowRoadDamageVisuals = false;
            closure.StagedOnlyProps = false;
            closure.ShowTemporarySignals = false;
            closure.AlternatingSignalPhase = false;
            closure.AlternatingSharedSignalGo = false;
            closure.VisualMergeStart = false;
            closure.VisualMergeEnd = false;
        }

        private void AddGeneratedCone(ConstructionClosure closure, NetCurve curve, float t, float lineSide, float offset)
        {
            t = math.clamp(t, 0.02f, 0.98f);
            float3 position = GetLaneOffsetPosition(curve, t, lineSide, offset);
            position.y += 0.12f;
            GameObject prop = CreateGeneratedCone(position, GetUnityRotationFromCurve(curve, t));
            if (prop != null)
                closure.VisualProps.Add(prop);
        }

        private GameObject CreateGeneratedCone(float3 position, Quaternion rotation)
        {
            EnsureRuntimeVisualAssets();
            GameObject root = CreateVisualRoot("RoadConstructionCone", position, rotation);
            CreateChildPrimitive(root.transform, "Base", PrimitiveType.Cube, new Vector3(0f, 0.03f, 0f), Quaternion.identity, new Vector3(0.72f, 0.06f, 0.72f), m_RubberMaterial);
            CreateChildPrimitive(root.transform, "BaseLip", PrimitiveType.Cube, new Vector3(0f, 0.08f, 0f), Quaternion.identity, new Vector3(0.58f, 0.035f, 0.58f), m_DarkMaterial);

            GameObject cone = new GameObject("Cone");
            cone.transform.SetParent(root.transform, false);
            cone.transform.localPosition = new Vector3(0f, 0.06f, 0f);
            cone.transform.localRotation = Quaternion.identity;
            cone.transform.localScale = new Vector3(0.58f, 0.92f, 0.58f);
            MeshFilter filter = cone.AddComponent<MeshFilter>();
            filter.sharedMesh = GetConeMesh();
            MeshRenderer renderer = cone.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = m_OrangeMaterial;

            CreateChildPrimitive(root.transform, "LowerStripe", PrimitiveType.Cylinder, new Vector3(0f, 0.34f, 0f), Quaternion.identity, new Vector3(0.42f, 0.022f, 0.42f), m_WhiteMaterial);
            CreateChildPrimitive(root.transform, "UpperStripe", PrimitiveType.Cylinder, new Vector3(0f, 0.57f, 0f), Quaternion.identity, new Vector3(0.28f, 0.018f, 0.28f), m_WhiteMaterial);
            CreateChildPrimitive(root.transform, "TopCap", PrimitiveType.Sphere, new Vector3(0f, 0.93f, 0f), Quaternion.identity, new Vector3(0.11f, 0.055f, 0.11f), m_OrangeMaterial);
            return root;
        }

        private GameObject CreateGeneratedBarricade(float3 position, Quaternion rotation)
        {
            EnsureRuntimeVisualAssets();
            GameObject root = CreateVisualRoot("RoadConstructionBarricade", position, rotation);
            CreateChildPrimitive(root.transform, "LeftLeg", PrimitiveType.Cube, new Vector3(-0.58f, 0.38f, 0f), Quaternion.identity, new Vector3(0.07f, 0.76f, 0.08f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "RightLeg", PrimitiveType.Cube, new Vector3(0.58f, 0.38f, 0f), Quaternion.identity, new Vector3(0.07f, 0.76f, 0.08f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "LeftFoot", PrimitiveType.Cube, new Vector3(-0.58f, 0.04f, 0f), Quaternion.identity, new Vector3(0.26f, 0.08f, 0.28f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "RightFoot", PrimitiveType.Cube, new Vector3(0.58f, 0.04f, 0f), Quaternion.identity, new Vector3(0.26f, 0.08f, 0.28f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "Board", PrimitiveType.Cube, new Vector3(0f, 0.72f, 0f), Quaternion.identity, new Vector3(1.38f, 0.30f, 0.09f), m_WhiteMaterial);
            CreateChildPrimitive(root.transform, "LowerBoard", PrimitiveType.Cube, new Vector3(0f, 0.46f, 0f), Quaternion.identity, new Vector3(1.20f, 0.16f, 0.075f), m_WhiteMaterial);

            CreateChildPrimitive(root.transform, "StripeA", PrimitiveType.Cube, new Vector3(-0.38f, 0.72f, -0.055f), Quaternion.Euler(0f, 0f, -24f), new Vector3(0.13f, 0.42f, 0.032f), m_RedMaterial);
            CreateChildPrimitive(root.transform, "StripeB", PrimitiveType.Cube, new Vector3(0f, 0.72f, -0.055f), Quaternion.Euler(0f, 0f, -24f), new Vector3(0.13f, 0.42f, 0.032f), m_RedMaterial);
            CreateChildPrimitive(root.transform, "StripeC", PrimitiveType.Cube, new Vector3(0.38f, 0.72f, -0.055f), Quaternion.Euler(0f, 0f, -24f), new Vector3(0.13f, 0.42f, 0.032f), m_RedMaterial);
            CreateChildPrimitive(root.transform, "LowerStripeA", PrimitiveType.Cube, new Vector3(-0.26f, 0.46f, -0.047f), Quaternion.Euler(0f, 0f, -24f), new Vector3(0.10f, 0.25f, 0.03f), m_RedMaterial);
            CreateChildPrimitive(root.transform, "LowerStripeB", PrimitiveType.Cube, new Vector3(0.20f, 0.46f, -0.047f), Quaternion.Euler(0f, 0f, -24f), new Vector3(0.10f, 0.25f, 0.03f), m_RedMaterial);
            CreateChildPrimitive(root.transform, "AmberLamp", PrimitiveType.Sphere, new Vector3(0f, 0.98f, -0.04f), Quaternion.identity, new Vector3(0.14f, 0.08f, 0.14f), m_AmberMaterial);
            return root;
        }

        private GameObject CreateGeneratedWorkSign(float3 position, Quaternion rotation)
        {
            EnsureRuntimeVisualAssets();
            GameObject root = CreateVisualRoot("RoadConstructionSign", position, rotation);
            CreateChildPrimitive(root.transform, "Post", PrimitiveType.Cube, new Vector3(0f, 0.52f, 0f), Quaternion.identity, new Vector3(0.08f, 1.04f, 0.08f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "Face", PrimitiveType.Cube, new Vector3(0f, 1.15f, -0.02f), Quaternion.Euler(0f, 0f, 45f), new Vector3(0.72f, 0.72f, 0.06f), m_YellowMaterial);
            CreateChildPrimitive(root.transform, "Border", PrimitiveType.Cube, new Vector3(0f, 1.15f, -0.055f), Quaternion.Euler(0f, 0f, 45f), new Vector3(0.52f, 0.52f, 0.025f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "CenterFill", PrimitiveType.Cube, new Vector3(0f, 1.15f, -0.075f), Quaternion.Euler(0f, 0f, 45f), new Vector3(0.42f, 0.42f, 0.027f), m_YellowMaterial);
            CreateChildPrimitive(root.transform, "Helmet", PrimitiveType.Cube, new Vector3(-0.11f, 1.31f, -0.095f), Quaternion.Euler(0f, 0f, -12f), new Vector3(0.18f, 0.05f, 0.022f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "Head", PrimitiveType.Sphere, new Vector3(-0.10f, 1.26f, -0.10f), Quaternion.identity, new Vector3(0.07f, 0.07f, 0.022f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "Body", PrimitiveType.Cube, new Vector3(-0.02f, 1.15f, -0.10f), Quaternion.Euler(0f, 0f, -20f), new Vector3(0.08f, 0.24f, 0.022f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "ShovelHandle", PrimitiveType.Cube, new Vector3(0.17f, 1.10f, -0.10f), Quaternion.Euler(0f, 0f, -34f), new Vector3(0.035f, 0.37f, 0.022f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "ShovelBlade", PrimitiveType.Cube, new Vector3(0.28f, 0.93f, -0.10f), Quaternion.Euler(0f, 0f, -34f), new Vector3(0.11f, 0.07f, 0.025f), m_DarkMaterial);
            return root;
        }

        private GameObject CreateGeneratedTemporarySignal(float3 position, Quaternion rotation, bool go)
        {
            EnsureRuntimeVisualAssets();
            GameObject root = CreateVisualRoot("RoadConstructionTemporarySignal", position, rotation);
            CreateChildPrimitive(root.transform, "WeightedBase", PrimitiveType.Cube, new Vector3(0f, 0.04f, 0f), Quaternion.identity, new Vector3(0.82f, 0.08f, 0.58f), m_RubberMaterial);
            CreateChildPrimitive(root.transform, "BatteryBox", PrimitiveType.Cube, new Vector3(0.23f, 0.24f, 0.04f), Quaternion.identity, new Vector3(0.30f, 0.32f, 0.24f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "Post", PrimitiveType.Cube, new Vector3(0f, 0.62f, 0f), Quaternion.identity, new Vector3(0.07f, 1.16f, 0.07f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "SolarPanel", PrimitiveType.Cube, new Vector3(0f, 1.78f, 0.03f), Quaternion.Euler(-18f, 0f, 0f), new Vector3(0.52f, 0.04f, 0.32f), m_BlueMaterial);
            CreateChildPrimitive(root.transform, "Head", PrimitiveType.Cube, new Vector3(0f, 1.32f, -0.03f), Quaternion.identity, new Vector3(0.38f, 0.76f, 0.20f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "RedHood", PrimitiveType.Cube, new Vector3(0f, 1.54f, -0.20f), Quaternion.identity, new Vector3(0.30f, 0.055f, 0.16f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "AmberHood", PrimitiveType.Cube, new Vector3(0f, 1.32f, -0.20f), Quaternion.identity, new Vector3(0.30f, 0.055f, 0.16f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "GreenHood", PrimitiveType.Cube, new Vector3(0f, 1.10f, -0.20f), Quaternion.identity, new Vector3(0.30f, 0.055f, 0.16f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "RedLens", PrimitiveType.Sphere, new Vector3(0f, 1.54f, -0.15f), Quaternion.identity, new Vector3(0.15f, 0.15f, 0.045f), go ? m_RubberMaterial : m_RedMaterial);
            CreateChildPrimitive(root.transform, "AmberLens", PrimitiveType.Sphere, new Vector3(0f, 1.32f, -0.15f), Quaternion.identity, new Vector3(0.13f, 0.13f, 0.040f), m_AmberMaterial);
            CreateChildPrimitive(root.transform, "GreenLens", PrimitiveType.Sphere, new Vector3(0f, 1.10f, -0.15f), Quaternion.identity, new Vector3(0.15f, 0.15f, 0.045f), go ? m_GreenMaterial : m_RubberMaterial);
            return root;
        }

        private bool HasSignalMergeNeighbor(ConstructionClosure closure, LaneSnapshot lane, bool atStart)
        {
            return HasVisualMergeNeighbor(closure, lane, atStart, 50f);
        }

        private Entity CreateTemporaryTrafficLightProp(float3 position, Quaternion rotation, bool go)
        {
            ResolvePropPrefabs();
            if (m_TrafficSignalPrefabs.Count == 0)
                return Entity.Null;

            Entity prefab = PickPrefab(m_TrafficSignalPrefabs);
            Entity prop = CreateConstructionProp(prefab, position, rotation);
            if (prop == Entity.Null)
                return Entity.Null;

            ApplyTrafficLightVisualState(prop, go);
            return prop;
        }

        private void ApplyTrafficLightVisualState(Entity prop, bool go)
        {
            if (prop == Entity.Null || !EntityManager.Exists(prop))
                return;

            Game.Objects.TrafficLight trafficLight = new Game.Objects.TrafficLight
            {
                m_State = GetTrafficLightVisualState(go),
                m_GroupMask0 = 1,
                m_GroupMask1 = 1
            };

            if (EntityManager.HasComponent<Game.Objects.TrafficLight>(prop))
                EntityManager.SetComponentData(prop, trafficLight);
            else
                EntityManager.AddComponentData(prop, trafficLight);

            if (!EntityManager.HasComponent<Updated>(prop))
                EntityManager.AddComponent<Updated>(prop);
        }

        private static Game.Objects.TrafficLightState GetTrafficLightVisualState(bool go)
        {
            Game.Objects.TrafficLightState state = go
                ? Game.Objects.TrafficLightState.Green
                : Game.Objects.TrafficLightState.Red;
            return state | (Game.Objects.TrafficLightState)((ushort)state << 4);
        }

        private GameObject CreateGeneratedMaintenanceTruck(float3 position, Quaternion rotation)
        {
            EnsureRuntimeVisualAssets();
            GameObject root = CreateVisualRoot("RoadConstructionMaintenanceVehicle", position, rotation);
            CreateChildPrimitive(root.transform, "Body", PrimitiveType.Cube, new Vector3(-0.22f, 0.42f, 0f), Quaternion.identity, new Vector3(2.15f, 0.58f, 0.95f), m_YellowMaterial);
            CreateChildPrimitive(root.transform, "Cab", PrimitiveType.Cube, new Vector3(0.70f, 0.78f, 0f), Quaternion.identity, new Vector3(0.72f, 0.74f, 0.88f), m_YellowMaterial);
            CreateChildPrimitive(root.transform, "Bed", PrimitiveType.Cube, new Vector3(-0.62f, 0.78f, 0f), Quaternion.identity, new Vector3(1.05f, 0.12f, 0.78f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "Beacon", PrimitiveType.Cylinder, new Vector3(0.70f, 1.18f, 0f), Quaternion.identity, new Vector3(0.18f, 0.10f, 0.18f), m_OrangeMaterial);
            CreateChildPrimitive(root.transform, "ArrowBoard", PrimitiveType.Cube, new Vector3(-1.15f, 1.10f, 0f), Quaternion.Euler(0f, 0f, 0f), new Vector3(0.10f, 0.64f, 0.82f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "ArrowLeft", PrimitiveType.Cube, new Vector3(-1.22f, 1.10f, -0.16f), Quaternion.Euler(0f, 0f, 32f), new Vector3(0.035f, 0.30f, 0.08f), m_AmberMaterial);
            CreateChildPrimitive(root.transform, "ArrowRight", PrimitiveType.Cube, new Vector3(-1.22f, 1.10f, 0.16f), Quaternion.Euler(0f, 0f, -32f), new Vector3(0.035f, 0.30f, 0.08f), m_AmberMaterial);
            CreateChildPrimitive(root.transform, "TailgateStripeA", PrimitiveType.Cube, new Vector3(-1.18f, 0.52f, -0.32f), Quaternion.Euler(0f, 0f, -22f), new Vector3(0.045f, 0.28f, 0.05f), m_RedMaterial);
            CreateChildPrimitive(root.transform, "TailgateStripeB", PrimitiveType.Cube, new Vector3(-1.18f, 0.52f, 0.02f), Quaternion.Euler(0f, 0f, -22f), new Vector3(0.045f, 0.28f, 0.05f), m_RedMaterial);
            CreateChildPrimitive(root.transform, "TailgateStripeC", PrimitiveType.Cube, new Vector3(-1.18f, 0.52f, 0.34f), Quaternion.Euler(0f, 0f, -22f), new Vector3(0.045f, 0.28f, 0.05f), m_RedMaterial);

            Quaternion wheelRotation = Quaternion.Euler(90f, 0f, 0f);
            CreateChildPrimitive(root.transform, "WheelFL", PrimitiveType.Cylinder, new Vector3(0.58f, 0.20f, -0.52f), wheelRotation, new Vector3(0.24f, 0.15f, 0.24f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "WheelFR", PrimitiveType.Cylinder, new Vector3(0.58f, 0.20f, 0.52f), wheelRotation, new Vector3(0.24f, 0.15f, 0.24f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "WheelRL", PrimitiveType.Cylinder, new Vector3(-0.82f, 0.20f, -0.52f), wheelRotation, new Vector3(0.24f, 0.15f, 0.24f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "WheelRR", PrimitiveType.Cylinder, new Vector3(-0.82f, 0.20f, 0.52f), wheelRotation, new Vector3(0.24f, 0.15f, 0.24f), m_DarkMaterial);
            return root;
        }

        private GameObject CreateGeneratedPoliceVehicle(float3 position, Quaternion rotation)
        {
            EnsureRuntimeVisualAssets();
            GameObject root = CreateVisualRoot("RoadConstructionPoliceSupportVehicle", position, rotation);
            CreateChildPrimitive(root.transform, "Body", PrimitiveType.Cube, new Vector3(0f, 0.38f, 0f), Quaternion.identity, new Vector3(1.85f, 0.46f, 0.86f), m_WhiteMaterial);
            CreateChildPrimitive(root.transform, "Hood", PrimitiveType.Cube, new Vector3(0.58f, 0.54f, 0f), Quaternion.identity, new Vector3(0.62f, 0.24f, 0.78f), m_WhiteMaterial);
            CreateChildPrimitive(root.transform, "Cab", PrimitiveType.Cube, new Vector3(-0.10f, 0.70f, 0f), Quaternion.identity, new Vector3(0.72f, 0.38f, 0.72f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "BlueStripeL", PrimitiveType.Cube, new Vector3(-0.18f, 0.45f, -0.45f), Quaternion.identity, new Vector3(1.15f, 0.12f, 0.035f), m_BlueMaterial);
            CreateChildPrimitive(root.transform, "BlueStripeR", PrimitiveType.Cube, new Vector3(-0.18f, 0.45f, 0.45f), Quaternion.identity, new Vector3(1.15f, 0.12f, 0.035f), m_BlueMaterial);
            CreateChildPrimitive(root.transform, "LightRed", PrimitiveType.Cube, new Vector3(-0.10f, 0.96f, -0.16f), Quaternion.identity, new Vector3(0.22f, 0.07f, 0.16f), m_RedMaterial);
            CreateChildPrimitive(root.transform, "LightBlue", PrimitiveType.Cube, new Vector3(-0.10f, 0.96f, 0.16f), Quaternion.identity, new Vector3(0.22f, 0.07f, 0.16f), m_BlueMaterial);

            Quaternion wheelRotation = Quaternion.Euler(90f, 0f, 0f);
            CreateChildPrimitive(root.transform, "WheelFL", PrimitiveType.Cylinder, new Vector3(0.58f, 0.17f, -0.47f), wheelRotation, new Vector3(0.21f, 0.13f, 0.21f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "WheelFR", PrimitiveType.Cylinder, new Vector3(0.58f, 0.17f, 0.47f), wheelRotation, new Vector3(0.21f, 0.13f, 0.21f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "WheelRL", PrimitiveType.Cylinder, new Vector3(-0.68f, 0.17f, -0.47f), wheelRotation, new Vector3(0.21f, 0.13f, 0.21f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "WheelRR", PrimitiveType.Cylinder, new Vector3(-0.68f, 0.17f, 0.47f), wheelRotation, new Vector3(0.21f, 0.13f, 0.21f), m_DarkMaterial);
            return root;
        }

        private GameObject CreateGeneratedRoadPatch(float3 position, Quaternion rotation, float width, float length)
        {
            EnsureRuntimeVisualAssets();
            GameObject root = CreateVisualRoot("RoadConstructionRepairPatch", position, rotation);
            CreateChildPrimitive(root.transform, "MilledSurface", PrimitiveType.Cube, new Vector3(0f, 0.010f, 0f), Quaternion.identity, new Vector3(width * 0.94f, 0.020f, length * 0.90f), m_AsphaltMaterial);
            CreateChildPrimitive(root.transform, "OpenCutA", PrimitiveType.Cube, new Vector3(-width * 0.16f, 0.030f, -length * 0.12f), Quaternion.Euler(0f, 8f, 0f), new Vector3(width * 0.34f, 0.026f, length * 0.28f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "OpenCutB", PrimitiveType.Cube, new Vector3(width * 0.22f, 0.032f, length * 0.16f), Quaternion.Euler(0f, -12f, 0f), new Vector3(width * 0.26f, 0.024f, length * 0.20f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "LeftSawCut", PrimitiveType.Cube, new Vector3(-width * 0.43f, 0.032f, 0f), Quaternion.identity, new Vector3(0.035f, 0.012f, length * 0.78f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "RightSawCut", PrimitiveType.Cube, new Vector3(width * 0.43f, 0.032f, 0f), Quaternion.identity, new Vector3(0.035f, 0.012f, length * 0.78f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "FrontSawCut", PrimitiveType.Cube, new Vector3(0f, 0.033f, length * 0.40f), Quaternion.identity, new Vector3(width * 0.74f, 0.012f, 0.032f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "BackSawCut", PrimitiveType.Cube, new Vector3(0f, 0.033f, -length * 0.40f), Quaternion.identity, new Vector3(width * 0.74f, 0.012f, 0.032f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "CrackA", PrimitiveType.Cube, new Vector3(-width * 0.10f, 0.045f, -length * 0.18f), Quaternion.Euler(0f, 18f, 0f), new Vector3(0.035f, 0.014f, length * 0.26f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "CrackB", PrimitiveType.Cube, new Vector3(width * 0.14f, 0.045f, length * 0.12f), Quaternion.Euler(0f, -28f, 0f), new Vector3(0.028f, 0.014f, length * 0.18f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "CrackC", PrimitiveType.Cube, new Vector3(width * 0.02f, 0.046f, length * 0.31f), Quaternion.Euler(0f, 38f, 0f), new Vector3(0.026f, 0.014f, length * 0.16f), m_DarkMaterial);
            CreateChildPrimitive(root.transform, "LooseAsphaltA", PrimitiveType.Cube, new Vector3(-width * 0.33f, 0.058f, length * 0.27f), Quaternion.Euler(0f, 25f, 0f), new Vector3(0.28f, 0.035f, 0.20f), m_AsphaltMaterial);
            CreateChildPrimitive(root.transform, "LooseAsphaltB", PrimitiveType.Cube, new Vector3(width * 0.34f, 0.056f, -length * 0.24f), Quaternion.Euler(0f, -18f, 0f), new Vector3(0.20f, 0.032f, 0.24f), m_AsphaltMaterial);
            return root;
        }

        private GameObject CreateVisualRoot(string name, float3 position, Quaternion rotation)
        {
            GameObject root = new GameObject(name);
            root.transform.position = ToVector3(position);
            root.transform.rotation = rotation;
            return root;
        }

        private GameObject CreateChildPrimitive(Transform parent, string name, PrimitiveType primitiveType, Vector3 localPosition, Quaternion localRotation, Vector3 localScale, Material material)
        {
            GameObject child = GameObject.CreatePrimitive(primitiveType);
            child.name = name;
            child.transform.SetParent(parent, false);
            child.transform.localPosition = localPosition;
            child.transform.localRotation = localRotation;
            child.transform.localScale = localScale;
            Renderer renderer = child.GetComponent<Renderer>();
            if (renderer != null && material != null)
                renderer.sharedMaterial = material;

            Component[] components = child.GetComponents<Component>();
            for (int i = 0; i < components.Length; i++)
            {
                Component component = components[i];
                if (component != null && component.GetType().Name.EndsWith("Collider"))
                    UnityEngine.Object.Destroy(component);
            }

            return child;
        }

        private Mesh GetConeMesh()
        {
            if (m_ConeMesh != null)
                return m_ConeMesh;

            const int segments = 16;
            Vector3[] vertices = new Vector3[segments + 2];
            int[] triangles = new int[segments * 6];
            vertices[0] = new Vector3(0f, 1f, 0f);
            vertices[segments + 1] = Vector3.zero;

            for (int i = 0; i < segments; i++)
            {
                float angle = (float)i / segments * math.PI * 2f;
                vertices[i + 1] = new Vector3(math.cos(angle) * 0.5f, 0f, math.sin(angle) * 0.5f);
            }

            int triangle = 0;
            for (int i = 0; i < segments; i++)
            {
                int current = i + 1;
                int next = ((i + 1) % segments) + 1;
                triangles[triangle++] = 0;
                triangles[triangle++] = current;
                triangles[triangle++] = next;
                triangles[triangle++] = segments + 1;
                triangles[triangle++] = next;
                triangles[triangle++] = current;
            }

            m_ConeMesh = new Mesh();
            m_ConeMesh.name = "RoadConstructionConeMesh";
            m_ConeMesh.vertices = vertices;
            m_ConeMesh.triangles = triangles;
            m_ConeMesh.RecalculateNormals();
            m_ConeMesh.RecalculateBounds();
            return m_ConeMesh;
        }

        private void EnsureRuntimeVisualAssets()
        {
            if (m_OrangeMaterial != null)
                return;

            m_OrangeMaterial = CreateRuntimeMaterial(new Color(1f, 0.38f, 0.02f, 1f));
            m_WhiteMaterial = CreateRuntimeMaterial(new Color(1f, 0.96f, 0.86f, 1f));
            m_RedMaterial = CreateRuntimeMaterial(new Color(0.88f, 0.05f, 0.04f, 1f));
            m_YellowMaterial = CreateRuntimeMaterial(new Color(1f, 0.76f, 0.05f, 1f));
            m_AmberMaterial = CreateRuntimeMaterial(new Color(1f, 0.58f, 0.03f, 1f));
            m_DarkMaterial = CreateRuntimeMaterial(new Color(0.05f, 0.06f, 0.07f, 1f));
            m_RubberMaterial = CreateRuntimeMaterial(new Color(0.015f, 0.016f, 0.018f, 1f));
            m_AsphaltMaterial = CreateRuntimeMaterial(new Color(0.18f, 0.18f, 0.17f, 1f));
            m_BlueMaterial = CreateRuntimeMaterial(new Color(0.03f, 0.25f, 0.85f, 1f));
            m_GreenMaterial = CreateRuntimeMaterial(new Color(0.02f, 0.78f, 0.12f, 1f));
        }

        private Material CreateRuntimeMaterial(Color color)
        {
            Shader shader = Shader.Find("HDRP/Lit");
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");
            if (shader == null)
                shader = Shader.Find("Unlit/Color");
            if (shader == null)
                return null;

            Material material = new Material(shader);
            material.name = "RoadConstructionRuntimeMaterial";
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);
            return material;
        }

        private void DestroyRuntimeVisualAssets()
        {
            DestroyRuntimeAsset(m_OrangeMaterial);
            DestroyRuntimeAsset(m_WhiteMaterial);
            DestroyRuntimeAsset(m_RedMaterial);
            DestroyRuntimeAsset(m_YellowMaterial);
            DestroyRuntimeAsset(m_AmberMaterial);
            DestroyRuntimeAsset(m_DarkMaterial);
            DestroyRuntimeAsset(m_RubberMaterial);
            DestroyRuntimeAsset(m_AsphaltMaterial);
            DestroyRuntimeAsset(m_BlueMaterial);
            DestroyRuntimeAsset(m_GreenMaterial);
            DestroyRuntimeAsset(m_ConeMesh);
            m_OrangeMaterial = null;
            m_WhiteMaterial = null;
            m_RedMaterial = null;
            m_YellowMaterial = null;
            m_AmberMaterial = null;
            m_DarkMaterial = null;
            m_RubberMaterial = null;
            m_AsphaltMaterial = null;
            m_BlueMaterial = null;
            m_GreenMaterial = null;
            m_ConeMesh = null;
        }

        private static void DestroyRuntimeAsset(UnityEngine.Object asset)
        {
            if (asset != null)
                UnityEngine.Object.Destroy(asset);
        }

        private void ResolvePropPrefabs()
        {
            if (m_PropPrefabsResolved)
                return;

            m_PropPrefabsResolved = true;
            NativeArray<Entity> prefabs = m_StaticObjectPrefabQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < prefabs.Length; i++)
                {
                    Entity prefab = prefabs[i];
                    if (!EntityManager.Exists(prefab) || !EntityManager.IsComponentEnabled<PrefabData>(prefab))
                        continue;

                    string prefabName = m_PrefabSystem != null ? m_PrefabSystem.GetPrefabName(prefab) : prefab.ToString();
                    if (string.IsNullOrEmpty(prefabName))
                        continue;

                    string name = prefabName.ToLowerInvariant();

                    if (ContainsAny(name, s_BarrierTerms) && IsReasonablePropSize(prefab, false))
                        AddUnique(m_BarrierPrefabs, prefab);
                    if (ContainsAny(name, s_ConeTerms) && IsReasonablePropSize(prefab, false))
                        AddUnique(m_ConePrefabs, prefab);
                    if (ContainsAny(name, s_SignTerms) && IsReasonablePropSize(prefab, false))
                        AddUnique(m_SignPrefabs, prefab);
                    if (ContainsAny(name, s_EquipmentTerms) && IsReasonablePropSize(prefab, true))
                        AddUnique(m_EquipmentPrefabs, prefab);
                    AddTrafficSignalPrefabIfMatch(prefab, name);
                }
            }
            finally
            {
                if (prefabs.IsCreated)
                    prefabs.Dispose();
            }

            NativeArray<Entity> trafficSignalPrefabs = m_TrafficSignalPrefabQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < trafficSignalPrefabs.Length; i++)
                {
                    Entity prefab = trafficSignalPrefabs[i];
                    if (!EntityManager.Exists(prefab) || !EntityManager.IsComponentEnabled<PrefabData>(prefab))
                        continue;

                    string prefabName = m_PrefabSystem != null ? m_PrefabSystem.GetPrefabName(prefab) : prefab.ToString();
                    AddTrafficSignalPrefabIfMatch(prefab, string.IsNullOrEmpty(prefabName) ? string.Empty : prefabName.ToLowerInvariant());
                }
            }
            finally
            {
                if (trafficSignalPrefabs.IsCreated)
                    trafficSignalPrefabs.Dispose();
            }

            Mod.log.Info($"Construction prop prefabs resolved: barriers={m_BarrierPrefabs.Count}, cones={m_ConePrefabs.Count}, signs={m_SignPrefabs.Count}, equipment={m_EquipmentPrefabs.Count}, trafficSignals={m_TrafficSignalPrefabs.Count}");
        }

        private void AddTrafficSignalPrefabIfMatch(Entity prefab, string name)
        {
            if ((EntityManager.HasComponent<TrafficLightData>(prefab) || ContainsAny(name, s_TrafficSignalTerms)) &&
                IsReasonableTrafficSignalSize(prefab))
            {
                AddUnique(m_TrafficSignalPrefabs, prefab);
            }
        }

        private PropPlacement SelectWorkZoneProp(int index, int count)
        {
            Entity prefab;
            if ((index == 0 || index == count - 1) && TryPickPrefab(m_BarrierPrefabs, out prefab))
                return new PropPlacement(prefab, true);

            if ((index % 2 == 0) && TryPickPrefab(m_ConePrefabs, out prefab))
                return new PropPlacement(prefab, false);

            if (TryPickPrefab(m_SignPrefabs, out prefab))
                return new PropPlacement(prefab, true);

            if (TryPickPrefab(m_BarrierPrefabs, out prefab))
                return new PropPlacement(prefab, true);

            if (TryPickPrefab(m_ConePrefabs, out prefab))
                return new PropPlacement(prefab, false);

            return default;
        }

        private bool TryPickPrefab(List<Entity> prefabs, out Entity prefab)
        {
            prefab = Entity.Null;
            if (prefabs.Count == 0)
                return false;

            prefab = PickPrefab(prefabs);
            return prefab != Entity.Null;
        }

        private Entity PickPrefab(List<Entity> prefabs)
        {
            if (prefabs.Count == 0)
                return Entity.Null;

            return prefabs[m_Random.NextInt(0, prefabs.Count)];
        }

        private Entity CreateConstructionProp(Entity prefab, float3 position, quaternion rotation)
        {
            ObjectData objectData;
            if (prefab == Entity.Null ||
                !EntityManager.Exists(prefab) ||
                !EntityManager.HasComponent<ObjectData>(prefab))
            {
                return Entity.Null;
            }

            objectData = EntityManager.GetComponentData<ObjectData>(prefab);
            if (!objectData.m_Archetype.Valid)
            {
                return Entity.Null;
            }

            Entity prop = EntityManager.CreateEntity();
            NativeArray<ComponentType> componentTypes = objectData.m_Archetype.GetComponentTypes(Allocator.Temp);
            try
            {
                for (int i = 0; i < componentTypes.Length; i++)
                    EntityManager.AddComponent(prop, componentTypes[i]);
            }
            finally
            {
                if (componentTypes.IsCreated)
                    componentTypes.Dispose();
            }

            EntityManager.SetComponentData(prop, new PrefabRef(prefab));
            EntityManager.SetComponentData(prop, new Game.Objects.Transform(position, rotation));

            if (EntityManager.HasComponent<PseudoRandomSeed>(prop))
                EntityManager.SetComponentData(prop, new PseudoRandomSeed(ref m_Random));
            if (!EntityManager.HasComponent<Created>(prop))
                EntityManager.AddComponent<Created>(prop);
            if (!EntityManager.HasComponent<Updated>(prop))
                EntityManager.AddComponent<Updated>(prop);

            return prop;
        }

        private bool IsReasonablePropSize(Entity prefab, bool equipment)
        {
            if (!EntityManager.HasComponent<ObjectGeometryData>(prefab))
                return true;

            ObjectGeometryData geometry = EntityManager.GetComponentData<ObjectGeometryData>(prefab);
            float footprint = math.max(math.abs(geometry.m_Size.x), math.abs(geometry.m_Size.z));
            float height = math.abs(geometry.m_Size.y);
            if (equipment)
                return footprint <= 24f && height <= 16f;

            return footprint <= 12f && height <= 10f;
        }

        private bool IsReasonableTrafficSignalSize(Entity prefab)
        {
            if (!EntityManager.HasComponent<ObjectGeometryData>(prefab))
                return true;

            ObjectGeometryData geometry = EntityManager.GetComponentData<ObjectGeometryData>(prefab);
            float footprint = math.max(math.abs(geometry.m_Size.x), math.abs(geometry.m_Size.z));
            float height = math.abs(geometry.m_Size.y);
            return footprint <= 8f && height <= 24f;
        }

        private static bool ContainsAny(string text, string[] terms)
        {
            for (int i = 0; i < terms.Length; i++)
            {
                if (text.Contains(terms[i]))
                    return true;
            }

            return false;
        }

        private static void AddUnique(List<Entity> prefabs, Entity prefab)
        {
            if (!prefabs.Contains(prefab))
                prefabs.Add(prefab);
        }

        private bool HasAvailableMaintenanceSupport()
        {
            if (m_MaintenanceDepotQuery.IsEmptyIgnoreFilter)
                return false;

            bool hasDepot = false;
            NativeArray<Entity> depots = m_MaintenanceDepotQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < depots.Length; i++)
                {
                    Entity depot = depots[i];
                    if (!EntityManager.Exists(depot) || !EntityManager.HasComponent<BuildingMaintenanceDepot>(depot))
                        continue;

                    hasDepot = true;
                    BuildingMaintenanceDepot data = EntityManager.GetComponentData<BuildingMaintenanceDepot>(depot);
                    if ((data.m_Flags & Game.Buildings.MaintenanceDepotFlags.HasAvailableVehicles) != 0)
                        return true;
                }
            }
            finally
            {
                if (depots.IsCreated)
                    depots.Dispose();
            }

            return hasDepot;
        }

        private bool HasAvailablePoliceSupport()
        {
            if (m_PoliceStationQuery.IsEmptyIgnoreFilter)
                return false;

            bool hasStation = false;
            NativeArray<Entity> stations = m_PoliceStationQuery.ToEntityArray(Allocator.Temp);
            try
            {
                for (int i = 0; i < stations.Length; i++)
                {
                    Entity station = stations[i];
                    if (!EntityManager.Exists(station) || !EntityManager.HasComponent<BuildingPoliceStation>(station))
                        continue;

                    hasStation = true;
                    BuildingPoliceStation data = EntityManager.GetComponentData<BuildingPoliceStation>(station);
                    if ((data.m_Flags & Game.Buildings.PoliceStationFlags.HasAvailablePatrolCars) != 0)
                    {
                        return true;
                    }
                }
            }
            finally
            {
                if (stations.IsCreated)
                    stations.Dispose();
            }

            return hasStation;
        }

        private NetCarLane BuildClosedLane(NetCarLane lane, Entity laneEntity)
        {
            lane.m_AccessRestriction = laneEntity;
            lane.m_Flags |= CarLaneFlags.Forbidden | CarLaneFlags.ForbidPassing | CarLaneFlags.Unsafe | CarLaneFlags.Stop;
            lane.m_Flags &= ~(CarLaneFlags.AllowEnter | CarLaneFlags.RightOfWay);
            lane.m_BlockageStart = 0;
            lane.m_BlockageEnd = byte.MaxValue;
            lane.m_CautionStart = 0;
            lane.m_CautionEnd = byte.MaxValue;

            return lane;
        }

        private NetCarLane BuildAlternatingConstructionLane(NetCarLane lane)
        {
            lane.m_AccessRestriction = Entity.Null;
            lane.m_Flags |= CarLaneFlags.TrafficLights | CarLaneFlags.AllowEnter;
            lane.m_Flags &= ~(CarLaneFlags.Forbidden | CarLaneFlags.Stop | CarLaneFlags.RightOfWay);
            lane.m_BlockageStart = byte.MaxValue;
            lane.m_BlockageEnd = 0;
            lane.m_CautionStart = byte.MaxValue;
            lane.m_CautionEnd = 0;

            return lane;
        }

        private static void ApplyAlternatingEntryBlock(ref NetCarLane lane)
        {
            lane.m_BlockageStart = 0;
            lane.m_BlockageEnd = ToBlockByte(kAlternatingEntryGateLength);
            lane.m_CautionStart = lane.m_BlockageStart;
            lane.m_CautionEnd = lane.m_BlockageEnd;
        }

        private static byte ToBlockByte(float value)
        {
            return (byte)math.clamp((int)math.round(math.saturate(value) * 255f), 0, 255);
        }

        private NetConnectionLane BuildClosedConnectionLane(NetConnectionLane lane, Entity laneEntity)
        {
            lane.m_AccessRestriction = laneEntity;
            lane.m_Flags &= ~(ConnectionLaneFlags.AllowEnter | ConnectionLaneFlags.AllowExit | ConnectionLaneFlags.NoRestriction);
            lane.m_Flags |= ConnectionLaneFlags.Disabled;
            lane.m_RoadTypes = RoadTypes.None;
            return lane;
        }

        private void RestoreClosure(ConstructionClosure closure, float now)
        {
            RemoveSupportVehicles(closure);
            RemoveIcon(closure);
            RemoveConstructionProps(closure);
            RemovePhysicalLaneBlockers(closure);
            RestoreTemporaryLaneSignals(closure);

            for (int i = 0; i < closure.Lanes.Count; i++)
            {
                LaneSnapshot snapshot = closure.Lanes[i];
                if (!EntityManager.Exists(snapshot.Lane) || !EntityManager.HasComponent<NetCarLane>(snapshot.Lane))
                    continue;

                EntityManager.SetComponentData(snapshot.Lane, snapshot.OriginalLane);
                MarkPathfindUpdated(snapshot.Lane);
            }

            RestoreConnectionLanes(closure);

            if (closure.Edge != Entity.Null)
                m_ReopenCooldowns[closure.Edge] = now + math.max(0f, Mod.m_Setting != null ? Mod.m_Setting.ReopenCooldownSeconds : 300f);

            Mod.log.Info($"Road construction ended on edge {closure.Edge.Index}");
        }

        private void RestoreAllClosures(float now)
        {
            for (int i = m_Closures.Count - 1; i >= 0; i--)
                RestoreClosure(m_Closures[i], now);
            m_Closures.Clear();
        }

        private void RefreshIcon(ConstructionClosure closure, Setting setting)
        {
            if (!setting.ShowClosureIcons)
            {
                RemoveIcon(closure);
                return;
            }

            if (setting.FullSegmentWorkZones &&
                setting.MergeNearbyConstructionSites &&
                closure.Lanes.Count != 0 &&
                HasVisualMergeNeighbor(closure, closure.Lanes[0], true, math.clamp(setting.ConstructionMergeRadiusMeters, 35f, 140f)))
            {
                RemoveIcon(closure);
                return;
            }

            Entity iconPrefab = GetClosureIcon(setting);
            if (iconPrefab == Entity.Null)
            {
                RemoveIcon(closure);
                return;
            }

            if (closure.IconVisible && closure.IconPrefab == iconPrefab)
                return;

            RemoveIcon(closure);
            IconCommandBuffer commandBuffer = m_IconCommandSystem.CreateCommandBuffer();
            commandBuffer.Add(
                closure.Edge,
                iconPrefab,
                closure.Location,
                IconPriority.Warning,
                IconClusterLayer.Default,
                IconFlags.IgnoreTarget | IconFlags.OnTop,
                Entity.Null,
                false,
                false,
                true,
                0f);

            closure.IconPrefab = iconPrefab;
            closure.IconVisible = true;
        }

        private void RemoveIcon(ConstructionClosure closure)
        {
            if (!closure.IconVisible || closure.IconPrefab == Entity.Null || m_IconCommandSystem == null)
                return;

            IconCommandBuffer commandBuffer = m_IconCommandSystem.CreateCommandBuffer();
            commandBuffer.Remove(closure.Edge, closure.IconPrefab, Entity.Null, 0);
            closure.IconVisible = false;
            closure.IconPrefab = Entity.Null;
        }

        private Entity GetClosureIcon(Setting setting)
        {
            if (m_TrafficConfigurationQuery.IsEmptyIgnoreFilter)
                return Entity.Null;

            TrafficConfigurationData data = m_TrafficConfigurationQuery.GetSingleton<TrafficConfigurationData>();
            if (setting.UseBottleneckIcon && data.m_BottleneckNotification != Entity.Null)
                return data.m_BottleneckNotification;
            if (data.m_RoadConnectionNotification != Entity.Null)
                return data.m_RoadConnectionNotification;
            if (data.m_DeadEndNotification != Entity.Null)
                return data.m_DeadEndNotification;
            return data.m_BottleneckNotification;
        }

        private float3 GetRoadLocation(Entity edge)
        {
            if (!EntityManager.Exists(edge) || !EntityManager.HasComponent<NetCurve>(edge))
                return float3.zero;

            NetCurve curve = EntityManager.GetComponentData<NetCurve>(edge);
            return (curve.m_Bezier.a + curve.m_Bezier.d) * 0.5f;
        }

        private float3 GetClosureLocation(Entity edge, List<LaneSnapshot> lanes)
        {
            if (lanes != null && lanes.Count != 0)
                return SampleCurve(lanes[0].Curve, 0.5f);

            return GetRoadLocation(edge);
        }

        private static float3 SampleCurve(NetCurve curve, float t)
        {
            float u = 1f - t;
            return curve.m_Bezier.a * (u * u * u) +
                   curve.m_Bezier.b * (3f * u * u * t) +
                   curve.m_Bezier.c * (3f * u * t * t) +
                   curve.m_Bezier.d * (t * t * t);
        }

        private static float3 GetCurveForward(NetCurve curve)
        {
            float3 forward = curve.m_Bezier.d - curve.m_Bezier.a;
            forward.y = 0f;
            if (math.lengthsq(forward) < 0.0001f)
                return new float3(0f, 0f, 1f);

            return math.normalize(forward);
        }

        private static float3 GetCurveForward(NetCurve curve, float t)
        {
            t = math.clamp(t, 0f, 1f);
            float u = 1f - t;
            float3 forward =
                (curve.m_Bezier.b - curve.m_Bezier.a) * (3f * u * u) +
                (curve.m_Bezier.c - curve.m_Bezier.b) * (6f * u * t) +
                (curve.m_Bezier.d - curve.m_Bezier.c) * (3f * t * t);
            forward.y = 0f;
            if (math.lengthsq(forward) < 0.0001f)
                return GetCurveForward(curve);

            return math.normalize(forward);
        }

        private static NetCurve AlignCurveDirection(NetCurve source, NetCurve directionReference)
        {
            float3 sourceForward = GetCurveForward(source, 0.5f);
            float3 referenceForward = GetCurveForward(directionReference, 0.5f);
            if (math.dot(sourceForward.xz, referenceForward.xz) >= 0f)
                return source;

            return ReverseCurve(source);
        }

        private static NetCurve ReverseCurve(NetCurve curve)
        {
            float3 a = curve.m_Bezier.a;
            float3 b = curve.m_Bezier.b;
            float3 c = curve.m_Bezier.c;
            float3 d = curve.m_Bezier.d;
            curve.m_Bezier.a = d;
            curve.m_Bezier.b = c;
            curve.m_Bezier.c = b;
            curve.m_Bezier.d = a;
            return curve;
        }

        private static float3 GetLaneOffsetPosition(NetCurve curve, float t, float side, float offset)
        {
            float3 forward = GetCurveForward(curve, t);
            return SampleCurve(curve, t) + GetCurveRight(forward) * (side * offset);
        }

        private static Quaternion GetUnityRotationFromCurve(NetCurve curve, float t)
        {
            return ToUnityQuaternion(GetRotationFromForward(GetCurveForward(curve, t)));
        }

        private static float3 GetCurveRight(float3 forward)
        {
            return new float3(forward.z, 0f, -forward.x);
        }

        private static float GetClosureSide(LaneSnapshot lane)
        {
            CarLaneFlags flags = lane.OriginalLane.m_Flags;
            if ((flags & CarLaneFlags.RightLimit) != 0)
                return -1f;
            if ((flags & CarLaneFlags.LeftLimit) != 0)
                return 1f;
            if ((flags & CarLaneFlags.ParkingRight) != 0)
                return -1f;
            if ((flags & CarLaneFlags.ParkingLeft) != 0)
                return 1f;

            return (lane.Lane.Index & 1) == 0 ? 1f : -1f;
        }

        private static quaternion GetRotationFromForward(float3 forward)
        {
            return quaternion.RotateY(math.atan2(forward.x, forward.z));
        }

        private static Vector3 ToVector3(float3 value)
        {
            return new Vector3(value.x, value.y, value.z);
        }

        private static Quaternion ToUnityQuaternion(quaternion value)
        {
            return new Quaternion(value.value.x, value.value.y, value.value.z, value.value.w);
        }

        private bool TryGetLaneOwner(Entity lane, out Entity owner)
        {
            owner = Entity.Null;
            if (lane == Entity.Null || !EntityManager.Exists(lane) || !EntityManager.HasComponent<Owner>(lane))
                return false;

            owner = EntityManager.GetComponentData<Owner>(lane).m_Owner;
            return owner != Entity.Null && EntityManager.Exists(owner);
        }

        private void MarkPathfindUpdated(Entity lane)
        {
            if (!EntityManager.Exists(lane) || EntityManager.HasComponent<PathfindUpdated>(lane))
                return;

            EntityManager.AddComponent<PathfindUpdated>(lane);
            if (!EntityManager.HasComponent<Updated>(lane))
                EntityManager.AddComponent<Updated>(lane);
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

        private bool IsAlreadyClosed(Entity edge)
        {
            for (int i = 0; i < m_Closures.Count; i++)
            {
                if (m_Closures[i].Edge == edge)
                    return true;
            }

            return false;
        }

        private bool IsOnCooldown(Entity edge, float now)
        {
            float until;
            if (!m_ReopenCooldowns.TryGetValue(edge, out until))
                return false;

            if (now < until)
                return true;

            m_ReopenCooldowns.Remove(edge);
            return false;
        }

        private void EnsureRandomSeed(Setting setting)
        {
            uint seed = (uint)math.max(1, (int)math.round(setting.RandomSeed));
            if (seed != m_CurrentSeed)
                SetRandomSeed(seed);
        }

        private void SetRandomSeed(uint seed)
        {
            m_CurrentSeed = math.max(1u, seed);
            m_Random = new Unity.Mathematics.Random(m_CurrentSeed);
        }

        private static bool LaneEquals(NetCarLane a, NetCarLane b)
        {
            return a.m_AccessRestriction == b.m_AccessRestriction &&
                   a.m_Flags == b.m_Flags &&
                   math.abs(a.m_DefaultSpeedLimit - b.m_DefaultSpeedLimit) < 0.0001f &&
                   math.abs(a.m_SpeedLimit - b.m_SpeedLimit) < 0.0001f &&
                   math.abs(a.m_Curviness - b.m_Curviness) < 0.0001f &&
                   a.m_CarriagewayGroup == b.m_CarriagewayGroup &&
                   a.m_BlockageStart == b.m_BlockageStart &&
                   a.m_BlockageEnd == b.m_BlockageEnd &&
                   a.m_CautionStart == b.m_CautionStart &&
                   a.m_CautionEnd == b.m_CautionEnd &&
                   a.m_FlowOffset == b.m_FlowOffset &&
                   a.m_LaneCrossCount == b.m_LaneCrossCount;
        }

        private static bool ConnectionLaneEquals(NetConnectionLane a, NetConnectionLane b)
        {
            return a.m_AccessRestriction == b.m_AccessRestriction &&
                   a.m_Flags == b.m_Flags &&
                   a.m_TrackTypes == b.m_TrackTypes &&
                   a.m_RoadTypes == b.m_RoadTypes;
        }

        private static bool ContainsLaneConditionSnapshot(List<LaneConditionSnapshot> snapshots, Entity lane)
        {
            for (int i = 0; i < snapshots.Count; i++)
            {
                if (snapshots[i].Lane == lane)
                    return true;
            }

            return false;
        }

        private sealed class ClosureCandidate
        {
            public readonly Entity Edge;
            public readonly List<LaneSnapshot> Lanes;
            public readonly List<ConnectionLaneSnapshot> ConnectionLanes;
            public readonly float3 Location;
            public readonly float ConditionScore;
            public readonly float Score;

            public ClosureCandidate(Entity edge, List<LaneSnapshot> lanes, List<ConnectionLaneSnapshot> connectionLanes, float3 location, float conditionScore, float score)
            {
                Edge = edge;
                Lanes = lanes;
                ConnectionLanes = connectionLanes;
                Location = location;
                ConditionScore = conditionScore;
                Score = score;
            }
        }

        private sealed class ConstructionClosure
        {
            public readonly Entity Edge;
            public readonly List<LaneSnapshot> Lanes;
            public readonly List<ConnectionLaneSnapshot> ConnectionLanes;
            public readonly List<LaneBlockerSnapshot> LaneBlockers;
            public readonly List<AlternatingSignalSnapshot> AlternatingSignalSnapshots;
            public readonly List<ConnectionLaneSnapshot> AlternatingEntryConnectionLanes;
            public readonly List<LaneBlockerSnapshot> AlternatingEntryBlockers;
            public readonly List<LaneConditionSnapshot> MaintenanceLaneConditions;
            public readonly List<Entity> Props;
            public readonly List<GameObject> VisualProps;
            public readonly float3 Location;
            public readonly float CreatedTime;
            public float EndTime;
            public Entity IconPrefab;
            public bool IconVisible;
            public int PropCount;
            public bool IncludeEquipmentProps;
            public bool UseGeneratedProps;
            public bool UsePhysicalLaneBlockers;
            public bool UseAlternatingControl;
            public bool WorkZoneActive;
            public bool SupportWaitTimedOut;
            public bool FullSegmentWorkZones;
            public bool ShowRoadDamageVisuals;
            public bool StagedOnlyProps;
            public bool ShowTemporarySignals;
            public bool AlternatingSignalPhase;
            public bool AlternatingSharedSignalGo;
            public bool ShowMaintenanceSupportVehicle;
            public bool ShowPoliceSupportVehicle;
            public float NextSupportRefreshTime;
            public float NextSupportArrivalCheckTime;
            public float NextPoliceSupportRequestTime;
            public bool CachedWorkZoneReady;
            public bool MaintenanceSupportRequested;
            public bool MaintenanceSupportArrived;
            public bool PoliceSupportArrived;
            public Entity MaintenanceSupportVehicle;
            public Entity PoliceSupportVehicle;
            public Entity MaintenanceSupportTarget;
            public Entity MaintenanceSupportRequest;
            public Entity MaintenanceHoldEvent;
            public Entity PoliceSupportSite;
            public Entity PoliceSupportRequest;
            public Entity SupportEvent;
            public bool VisualMergeStart;
            public bool VisualMergeEnd;
            public bool MaintenanceConsumerCaptured;
            public bool MaintenanceConsumerExisted;
            public MaintenanceConsumer OriginalMaintenanceConsumer;
            public bool NetConditionCaptured;
            public NetCondition OriginalNetCondition;

            public ConstructionClosure(Entity edge, List<LaneSnapshot> lanes, List<ConnectionLaneSnapshot> connectionLanes, float3 location, float createdTime)
            {
                Edge = edge;
                Lanes = lanes;
                ConnectionLanes = connectionLanes;
                LaneBlockers = new List<LaneBlockerSnapshot>(4);
                AlternatingSignalSnapshots = new List<AlternatingSignalSnapshot>(8);
                AlternatingEntryConnectionLanes = new List<ConnectionLaneSnapshot>(8);
                AlternatingEntryBlockers = new List<LaneBlockerSnapshot>(4);
                MaintenanceLaneConditions = new List<LaneConditionSnapshot>(8);
                Props = new List<Entity>(16);
                VisualProps = new List<GameObject>(16);
                Location = location;
                CreatedTime = createdTime;
                EndTime = float.PositiveInfinity;
                IconPrefab = Entity.Null;
                IconVisible = false;
                PropCount = 0;
                IncludeEquipmentProps = false;
                UseGeneratedProps = false;
                UsePhysicalLaneBlockers = false;
                UseAlternatingControl = false;
                WorkZoneActive = false;
                SupportWaitTimedOut = false;
                FullSegmentWorkZones = false;
                ShowRoadDamageVisuals = false;
                StagedOnlyProps = false;
                ShowTemporarySignals = false;
                AlternatingSignalPhase = false;
                AlternatingSharedSignalGo = false;
                ShowMaintenanceSupportVehicle = false;
                ShowPoliceSupportVehicle = false;
                NextSupportRefreshTime = 0f;
                NextSupportArrivalCheckTime = 0f;
                NextPoliceSupportRequestTime = 0f;
                CachedWorkZoneReady = false;
                MaintenanceSupportRequested = false;
                MaintenanceSupportArrived = false;
                PoliceSupportArrived = false;
                MaintenanceSupportVehicle = Entity.Null;
                PoliceSupportVehicle = Entity.Null;
                MaintenanceSupportTarget = Entity.Null;
                MaintenanceSupportRequest = Entity.Null;
                MaintenanceHoldEvent = Entity.Null;
                PoliceSupportSite = Entity.Null;
                PoliceSupportRequest = Entity.Null;
                SupportEvent = Entity.Null;
                VisualMergeStart = false;
                VisualMergeEnd = false;
                MaintenanceConsumerCaptured = false;
                MaintenanceConsumerExisted = false;
                OriginalMaintenanceConsumer = default;
                NetConditionCaptured = false;
                OriginalNetCondition = default;
            }
        }

        private readonly struct EmergencyVehicleSnapshot
        {
            public readonly Entity Vehicle;
            public readonly Entity RoadOwner;
            public readonly float3 Position;

            public EmergencyVehicleSnapshot(Entity vehicle, Entity roadOwner, float3 position)
            {
                Vehicle = vehicle;
                RoadOwner = roadOwner;
                Position = position;
            }
        }

        private readonly struct LaneSnapshot
        {
            public readonly Entity Lane;
            public readonly NetCarLane OriginalLane;
            public readonly NetCurve Curve;

            public LaneSnapshot(Entity lane, NetCarLane originalLane, NetCurve curve)
            {
                Lane = lane;
                OriginalLane = originalLane;
                Curve = curve;
            }
        }

        private readonly struct ConnectionLaneSnapshot
        {
            public readonly Entity Lane;
            public readonly NetConnectionLane OriginalLane;

            public ConnectionLaneSnapshot(Entity lane, NetConnectionLane originalLane)
            {
                Lane = lane;
                OriginalLane = originalLane;
            }
        }

        private readonly struct LaneBlockerSnapshot
        {
            public readonly Entity Lane;
            public readonly Entity Blocker;

            public LaneBlockerSnapshot(Entity lane, Entity blocker)
            {
                Lane = lane;
                Blocker = blocker;
            }
        }

        private readonly struct AlternatingSignalSnapshot
        {
            public readonly Entity Lane;
            public readonly NetCarLane OriginalLane;
            public readonly bool HadLaneSignal;
            public readonly LaneSignal OriginalLaneSignal;

            public AlternatingSignalSnapshot(Entity lane, NetCarLane originalLane, bool hadLaneSignal, LaneSignal originalLaneSignal)
            {
                Lane = lane;
                OriginalLane = originalLane;
                HadLaneSignal = hadLaneSignal;
                OriginalLaneSignal = originalLaneSignal;
            }
        }

        private readonly struct LaneConditionSnapshot
        {
            public readonly Entity Lane;
            public readonly LaneCondition OriginalCondition;

            public LaneConditionSnapshot(Entity lane, LaneCondition originalCondition)
            {
                Lane = lane;
                OriginalCondition = originalCondition;
            }
        }

        private readonly struct PropPlacement
        {
            public readonly Entity Prefab;
            public readonly bool RotateAcrossLane;

            public PropPlacement(Entity prefab, bool rotateAcrossLane)
            {
                Prefab = prefab;
                RotateAcrossLane = rotateAcrossLane;
            }
        }
    }
}
