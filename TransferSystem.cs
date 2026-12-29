using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Areas;
using Game.Buildings;
using Game.City;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Pathfind;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Game.Vehicles;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Debug = UnityEngine.Debug;
using DeathcareFacility = Game.Buildings.DeathcareFacility;
using Hearse = Game.Vehicles.Hearse;
using Random = Unity.Mathematics.Random;

namespace CemeteryTransfers
{
    internal struct CemeteryStatus
    {
        internal int Capacity, Used, Stored, Needed, Load, RetryMinutes;
        internal Entity Crematorium, Vehicle, RetryCrematorium;
        internal string State, Failure;
        internal bool FailedReturning;
    }

    public sealed partial class TransferSystem : GameSystemBase, IDefaultSerializable
    {
        private const uint DispatchInterval = 2048;
        private const uint RetryInterval = TimeSystem.kTicksPerDay / 8;
        private const uint TripTimeout = TimeSystem.kTicksPerDay / 2;
        private const int MaxLoad = 4;
        private EntityQuery facilities, vehiclePrefabs, movingHearses;
        private HealthcareVehicleSelectData selector;
        private SimulationSystem simulation;
        private CityConfigurationSystem configuration;
        private readonly List<Trip> trips = new List<Trip>();
        private readonly List<FailedPair> failures = new List<FailedPair>();
        private readonly HashSet<(Entity Cemetery, Entity Crematorium)> onCooldown = new HashSet<(Entity, Entity)>();
        private readonly Dictionary<Entity, int> cemeteryLoads = new Dictionary<Entity, int>();
        // The last dispatch result is informational only. No saved queue data changes.
        private readonly Dictionary<Entity, string> waiting = new Dictionary<Entity, string>();
        private System.Predicate<Entity> retryFacilityExists;
        private readonly DispatchRotation rotation = new DispatchRotation();
        private readonly List<(Entity Site, DeathcareFacilityData Data, float3 Position, int Room)> crematoria =
            new List<(Entity, DeathcareFacilityData, float3, int)>();
        private uint lastDispatch;
        private bool scanned;

        private struct Trip
        {
            public Entity Cemetery, Crematorium, Vehicle;
            public uint Start;
            public int Capacity, Cargo;
        }

        private struct FailedPair
        {
            public Entity Cemetery, Crematorium;
            public uint Frame;
            // The reason and leg are available only for failures observed this session.
            public string Reason;
            public bool Returning;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            configuration = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            selector = new HealthcareVehicleSelectData(this);
            vehiclePrefabs = GetEntityQuery(HealthcareVehicleSelectData.GetEntityQueryDesc());
            movingHearses = GetEntityQuery(new EntityQueryDesc {
                All = new[] { ComponentType.ReadOnly<CarCurrentLane>(), ComponentType.ReadOnly<Hearse>(),
                    ComponentType.ReadOnly<PathOwner>(), ComponentType.ReadOnly<Target>(), ComponentType.ReadOnly<Owner>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<OutOfControl>() }
            });
            facilities = GetEntityQuery(new EntityQueryDesc {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadWrite<DeathcareFacility>(),
                    ComponentType.ReadOnly<Game.Objects.Transform>(), ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<Patient>(), ComponentType.ReadOnly<Efficiency>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(),
                    ComponentType.ReadOnly<Destroyed>(), ComponentType.ReadOnly<Abandoned>(),
                    ComponentType.ReadOnly<UnderConstruction>(), ComponentType.ReadOnly<Game.Objects.OutsideConnection>() }
            });
            retryFacilityExists = IsCurrentFacility;
        }

        public override int GetUpdateInterval(SystemUpdatePhase phase) => 16;
        public override int GetUpdateOffset(SystemUpdatePhase phase) => 11;

        protected override void OnUpdate()
        {
            if (!GameManager.instance.gameMode.IsGame()) return;
            uint frame = simulation.frameIndex;
            for (int i = trips.Count - 1; i >= 0; i--)
                if (AdvanceTrip(trips[i], i, frame)) trips.RemoveAt(i);
            if (scanned && frame - lastDispatch < DispatchInterval) return;
            lastDispatch = frame;
            scanned = true;
            Dispatch(frame);
        }

        private string InactiveReason(Entity entity)
        {
            var building = EntityManager.GetComponentData<Building>(entity);
            if (BuildingUtils.CheckOption(building, BuildingOption.Inactive)) return "inactive";
            if (!EntityManager.Exists(building.m_RoadEdge)) return "noRoad";
            var efficiency = EntityManager.GetBuffer<Efficiency>(entity, true);
            if (BuildingUtils.GetImmediateEfficiency(efficiency) <= 0 || BuildingUtils.GetEfficiency(efficiency) <= 0)
                return "noEfficiency";
            return null;
        }

        private bool TryFacility(Entity entity, out DeathcareFacilityData data)
        {
            data = default;
            if (!EntityManager.Exists(entity) || !facilities.MatchesIgnoreFilter(entity)) return false;
            if (InactiveReason(entity) != null) return false;
            var prefab = EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab;
            return UpgradeUtils.TryGetCombinedComponent(EntityManager, entity, prefab, out data) && data.m_StorageCapacity > 0;
        }

        private bool IsCurrentFacility(Entity site) =>
            site != Entity.Null && EntityManager.Exists(site) && facilities.MatchesIgnoreFilter(site);

        private bool TryCemetery(Entity site, out DeathcareFacilityData data)
        {
            data = default;
            if (!IsCurrentFacility(site)) return false;
            var prefab = EntityManager.GetComponentData<PrefabRef>(site).m_Prefab;
            return EntityManager.Exists(prefab) &&
                UpgradeUtils.TryGetCombinedComponent(EntityManager, site, prefab, out data) &&
                data.m_LongTermStorage && data.m_StorageCapacity > 0;
        }

        internal bool IsCemetery(Entity site) => TryCemetery(site, out _);

        internal bool TryGetStatus(Entity cemetery, out CemeteryStatus status)
        {
            status = default;
            if (!TryCemetery(cemetery, out var data)) return false;
            status.Capacity = data.m_StorageCapacity;
            status.Stored = EntityManager.GetComponentData<DeathcareFacility>(cemetery).m_LongTermStoredCount;
            status.Used = Occupancy(cemetery, status.Stored);
            status.Needed = TransfersNeeded(status.Used, status.Capacity);
            ReadRetry(cemetery, simulation.frameIndex, ref status);
            foreach (var trip in trips)
            {
                if (trip.Cemetery != cemetery || !StillAssigned(trip)) continue;
                status.Vehicle = trip.Vehicle;
                status.Crematorium = trip.Crematorium;
                status.State = trip.Cargo > 0 ? "returning" :
                    EntityManager.HasComponent<Unspawned>(trip.Vehicle) ? "dispatching" : "outbound";
                status.Load = trip.Cargo > 0 ? trip.Cargo : trip.Capacity;
                return true;
            }
            status.State = InactiveReason(cemetery);
            if (status.State != null) return true;
            if (status.Needed == 0) status.State = "ready";
            else if (status.Stored <= 0) status.State = "noStored";
            else if (!waiting.TryGetValue(cemetery, out status.State) ||
                (status.State == "cooldown" && status.RetryMinutes == 0)) status.State = "waiting";
            return true;
        }

        // A native service call can take the vehicle between the last transfer
        // tick and an info panel refresh. Never identify it as our current hearse.
        private bool StillAssigned(Trip trip)
        {
            var vehicle = trip.Vehicle;
            bool returning = trip.Cargo > 0;
            return IsCurrentFacility(trip.Crematorium) &&
                EntityManager.Exists(vehicle) && movingHearses.MatchesIgnoreFilter(vehicle) &&
                EntityManager.GetComponentData<Owner>(vehicle).m_Owner == trip.Crematorium &&
                !VehicleUtils.PathfindFailed(EntityManager.GetComponentData<PathOwner>(vehicle)) &&
                EntityManager.GetComponentData<Target>(vehicle).m_Target == (returning ? trip.Crematorium : trip.Cemetery) &&
                EntityManager.HasBuffer<ServiceDispatch>(vehicle) &&
                IsTransferVehicle(EntityManager.GetComponentData<Hearse>(vehicle), returning,
                    EntityManager.GetBuffer<ServiceDispatch>(vehicle, true).Length);
        }

        private void ReadRetry(Entity cemetery, uint frame, ref CemeteryStatus status)
        {
            status.RetryMinutes = 0;
            status.RetryCrematorium = Entity.Null;
            status.Failure = string.Empty;
            status.FailedReturning = false;
            uint earliest = uint.MaxValue;
            foreach (var pair in failures)
            {
                if (pair.Cemetery != cemetery) continue;
                uint elapsed = unchecked(frame - pair.Frame);
                if (elapsed >= RetryInterval || RetryInterval - elapsed >= earliest) continue;
                // A demolished facility may have a pending cooldown until the next scan.
                // Skip it in the panel without altering the saved dispatch history.
                if (!retryFacilityExists(pair.Crematorium)) continue;
                earliest = RetryInterval - elapsed;
                status.RetryCrematorium = pair.Crematorium;
                status.Failure = pair.Reason ?? string.Empty;
                status.FailedReturning = pair.Returning;
            }
            if (earliest != uint.MaxValue)
                status.RetryMinutes = (int)((1440L * earliest + TimeSystem.kTicksPerDay - 1) / TimeSystem.kTicksPerDay);
        }

        private int Occupancy(Entity site, int stored) =>
            (int)System.Math.Min(int.MaxValue, (long)stored + EntityManager.GetBuffer<Patient>(site, true).Length);

        private static int TransfersNeeded(int used, int capacity)
        {
            // Floor 95% of capacity so even a fractional free slot rounds up to a whole one.
            int targetOccupancy = (int)(19L * capacity / 20);
            return math.max(0, used - targetOccupancy);
        }

        private int IntakeRoom(Entity site, DeathcareFacilityData data)
        {
            if (data.m_LongTermStorage || data.m_ProcessingRate <= 0) return 0;
            int stored = EntityManager.GetComponentData<DeathcareFacility>(site).m_LongTermStoredCount;
            return TransferIntakeRoom(data.m_StorageCapacity, Occupancy(site, stored));
        }

        // A transfer may fill at most half of the slots, even when capacity is odd.
        private static int TransferIntakeRoom(int capacity, int occupied) =>
            math.max(0, capacity / 2 - occupied);

        private bool HasSpareHearse(Entity site, DeathcareFacilityData data)
        {
            if (!EntityManager.HasBuffer<OwnedVehicle>(site) || !EntityManager.HasBuffer<ServiceDispatch>(site)) return false;
            var pending = EntityManager.GetBuffer<ServiceDispatch>(site, true);
            if (pending.Length > 0) return false;
            var efficiency = EntityManager.GetBuffer<Efficiency>(site, true);
            float effective = math.min(BuildingUtils.GetEfficiency(efficiency), BuildingUtils.GetImmediateEfficiency(efficiency));
            int fleet = BuildingUtils.GetVehicleCapacity(effective, data.m_HearseCapacity);
            var owned = EntityManager.GetBuffer<OwnedVehicle>(site, true);
            int busy = 0;
            for (int i = 0; i < owned.Length; i++)
            {
                var vehicle = owned[i].m_Vehicle;
                if (EntityManager.HasComponent<Hearse>(vehicle) && !EntityManager.HasComponent<ParkedCar>(vehicle)
                    && !EntityManager.HasComponent<Deleted>(vehicle)) busy++;
            }
            // A one-vehicle facility can work when idle. Larger fleets keep one vehicle for regular calls.
            return fleet - busy > (fleet > 1 ? 1 : 0);
        }

        private void RefreshCooldowns(uint frame)
        {
            // Keep the original save layout and order. Index the current
            // cooldowns once for all cemetery/crematorium comparisons.
            onCooldown.Clear();
            int kept = 0;
            for (int i = 0; i < failures.Count; i++)
            {
                var pair = failures[i];
                if (unchecked(frame - pair.Frame) >= RetryInterval) continue;
                if (i != kept) failures[kept] = pair;
                kept++;
                onCooldown.Add((pair.Cemetery, pair.Crematorium));
            }
            if (kept < failures.Count) failures.RemoveRange(kept, failures.Count - kept);
        }

        private void Dispatch(uint frame)
        {
            RefreshCooldowns(frame);
            cemeteryLoads.Clear();
            waiting.Clear();
            crematoria.Clear();
            using (var sites = facilities.ToEntityArray(Allocator.Temp))
            {
                foreach (var site in sites)
                {
                    if (IsReserved(site) || !TryFacility(site, out var data)) continue;
                    if (data.m_LongTermStorage)
                    {
                        int stored = EntityManager.GetComponentData<DeathcareFacility>(site).m_LongTermStoredCount;
                        if (stored <= 0) continue;
                        int used = Occupancy(site, stored);
                        int load = math.min(stored, TransfersNeeded(used, data.m_StorageCapacity));
                        if (load > 0)
                        {
                            cemeteryLoads.Add(site, load);
                            // Includes cemeteries not reached before all homes were assigned.
                            waiting[site] = "noHome";
                        }
                    }
                    else if (data.m_ProcessingRate > 0)
                        crematoria.Add((site, data, default, 0));
                }
            }
            int readyCemeteries = cemeteryLoads.Count;
            // Keep an active trip's place across scans. A zero load cannot request another vehicle.
            foreach (var trip in trips)
                if (trip.Cemetery != Entity.Null) cemeteryLoads[trip.Cemetery] = 0;
            rotation.Refresh(cemeteryLoads);
            if (readyCemeteries == 0) return;
            for (int i = crematoria.Count - 1; i >= 0; i--)
            {
                var candidate = crematoria[i];
                candidate.Room = IntakeRoom(candidate.Site, candidate.Data);
                if (candidate.Room <= 0 || !HasSpareHearse(candidate.Site, candidate.Data))
                {
                    crematoria.RemoveAt(i);
                    continue;
                }
                candidate.Position = EntityManager.GetComponentData<Game.Objects.Transform>(candidate.Site).m_Position;
                crematoria[i] = candidate;
            }
            if (crematoria.Count == 0) return;
            EntityManager.CompleteDependencyBeforeRO<ServiceDistrict>();
            rotation.Dispatch(crematoria.Count, frame, TryDispatch);
        }

        private bool TryDispatch(Entity source, uint frame)
        {
            int load = cemeteryLoads[source];
            if (load <= 0) return false;
            int index = FindCrematorium(source);
            if (index < 0) return false;
            var destination = crematoria[index];
            if (!SendHearse(source, destination.Site, math.min(load, destination.Room), frame))
            {
                waiting[source] = "noVehicle";
                return false;
            }
            waiting.Remove(source);
            crematoria.RemoveAt(index);
            return true;
        }

        private bool IsReserved(Entity site)
        {
            foreach (var trip in trips)
                if (trip.Cemetery == site || trip.Crematorium == site) return true;
            return false;
        }

        private Entity DistrictOf(Entity source) =>
            EntityManager.HasComponent<CurrentDistrict>(source)
                ? EntityManager.GetComponentData<CurrentDistrict>(source).m_District : Entity.Null;

        private int FindCrematorium(Entity source)
        {
            int best = -1;
            bool covered = false, available = false;
            float bestDistance = float.MaxValue;
            float3 position = EntityManager.GetComponentData<Game.Objects.Transform>(source).m_Position;
            var districts = GetBufferLookup<ServiceDistrict>(true);
            Entity district = DistrictOf(source);
            for (int i = 0; i < crematoria.Count; i++)
            {
                var destination = crematoria[i];
                if (!AreaUtils.CheckServiceDistrict(district, destination.Site, districts)) continue;
                covered = true;
                if (onCooldown.Count != 0 && onCooldown.Contains((source, destination.Site))) continue;
                available = true;
                float distance = math.distancesq(position, destination.Position);
                if (distance < bestDistance) { best = i; bestDistance = distance; }
            }
            if (best < 0) waiting[source] = !covered ? "district" : available ? "waiting" : "cooldown";
            return best;
        }

        private bool SendHearse(Entity source, Entity home, int excess, uint frame)
        {
            Random random = RandomSeed.Next().GetRandom(home.Index);
            JobHandle ready = default;
            selector.PreUpdate(this, configuration, vehiclePrefabs, Allocator.TempJob, out ready);
            Entity prefab;
            try
            {
                ready.Complete();
                prefab = selector.SelectVehicle(ref random, HealthcareRequestType.Hearse, RoadTypes.Car);
            }
            finally { selector.PostUpdate(ready); }
            if (prefab == Entity.Null) return false;
            int load = math.min(math.min(MaxLoad, excess), EntityManager.GetComponentData<HearseData>(prefab).m_CorpseCapacity);
            if (load <= 0) return false;
            var transform = EntityManager.GetComponentData<Game.Objects.Transform>(home);
            var vehicle = EntityManager.CreateEntity(EntityManager.GetComponentData<ObjectData>(prefab).m_Archetype);
            EntityManager.SetComponentData(vehicle, transform);
            EntityManager.SetComponentData(vehicle, new PrefabRef(prefab));
            EntityManager.SetComponentData(vehicle, new PseudoRandomSeed(ref random));
            EntityManager.AddComponentData(vehicle, new TripSource(home));
            EntityManager.AddComponent<Unspawned>(vehicle);
            EntityManager.AddComponentData(vehicle, new Owner(home));
            EntityManager.SetComponentData(vehicle, new Hearse(Entity.Null, 0));
            EntityManager.SetComponentData(vehicle, new Target(source));
            EntityManager.SetComponentData(vehicle, new PathOwner(PathFlags.Obsolete));
            trips.Add(new Trip { Cemetery = source, Crematorium = home, Vehicle = vehicle, Capacity = load, Start = frame });
            Debug.Log($"[CemeteryTransfers] Dispatched {vehicle} from {home} to {source}.");
            return true;
        }

        // The native AI clears ServiceDispatch while Transporting. Never set that flag on a
        // vehicle that has been reassigned, even if its new target happens to be the same site.
        private static bool IsTransferVehicle(Hearse hearse, bool returning, int dispatchCount)
        {
            const HearseFlags active = HearseFlags.Dispatched | HearseFlags.AtTarget | HearseFlags.Disembarking | HearseFlags.Disabled;
            return dispatchCount == 0 && hearse.m_TargetCorpse == Entity.Null &&
                (hearse.m_State & active) == 0 &&
                ((hearse.m_State & HearseFlags.Returning) != 0) == returning &&
                (returning || (hearse.m_State & HearseFlags.Transporting) == 0);
        }

        private bool AdvanceTrip(Trip trip, int index, uint frame)
        {
            var vehicle = trip.Vehicle;
            if (!EntityManager.Exists(vehicle) || !movingHearses.MatchesIgnoreFilter(vehicle))
                return Fail(trip, frame, "vehicle unavailable");
            if (EntityManager.GetComponentData<Owner>(vehicle).m_Owner != trip.Crematorium)
                return Fail(trip, frame, "vehicle owner changed");
            var path = EntityManager.GetComponentData<PathOwner>(vehicle);
            var target = EntityManager.GetComponentData<Target>(vehicle);
            var hearse = EntityManager.GetComponentData<Hearse>(vehicle);
            bool returning = trip.Cargo > 0;
            if (VehicleUtils.PathfindFailed(path)) return Fail(trip, frame, "pathfinding failed");
            if (target.m_Target != (returning ? trip.Crematorium : trip.Cemetery))
                return Fail(trip, frame, "vehicle target changed");
            if (!EntityManager.HasBuffer<ServiceDispatch>(vehicle))
                return Fail(trip, frame, "dispatch buffer unavailable");
            int dispatches = EntityManager.GetBuffer<ServiceDispatch>(vehicle, true).Length;
            if (!IsTransferVehicle(hearse, returning, dispatches))
                return Fail(trip, frame, dispatches != 0 ? "native dispatch" : "hearse state changed");
            if (frame - trip.Start >= TripTimeout)
            {
                if (!returning) ReturnHome(trip, ref path, ref target, ref hearse);
                return Fail(trip, frame, "trip timed out");
            }
            if (returning && (hearse.m_State & HearseFlags.Transporting) == 0)
            {
                // The base AI made its normal turn home on the preceding tick. Keep it reserved in transit.
                hearse.m_State |= HearseFlags.Transporting;
                EntityManager.SetComponentData(vehicle, hearse);
            }
            if ((path.m_State & (PathFlags.Pending | PathFlags.Obsolete | PathFlags.Updated)) != 0 ||
                EntityManager.HasComponent<Unspawned>(vehicle)) return false;
            var lane = EntityManager.GetComponentData<CarCurrentLane>(vehicle);
            if (!VehicleUtils.PathEndReached(lane) && !VehicleUtils.ParkingSpaceReached(lane, path)) return false;
            int load = 0;
            // District assignments may change on either leg, including after loading a save.
            EntityManager.CompleteDependencyBeforeRO<ServiceDistrict>();
            if (TryFacility(trip.Cemetery, out var source) && source.m_LongTermStorage &&
                TryFacility(trip.Crematorium, out var destination) &&
                AreaUtils.CheckServiceDistrict(DistrictOf(trip.Cemetery), trip.Crematorium, GetBufferLookup<ServiceDistrict>(true)))
            {
                int stored = EntityManager.GetComponentData<DeathcareFacility>(trip.Cemetery).m_LongTermStoredCount;
                int excess = TransfersNeeded(Occupancy(trip.Cemetery, stored), source.m_StorageCapacity);
                load = math.min(math.min(stored, excess), math.min(IntakeRoom(trip.Crematorium, destination),
                    returning ? trip.Cargo : trip.Capacity));
            }
            if (!returning)
            {
                trip.Cargo = load;
                // The native pickup tick sees the end of this same path and sends the empty vehicle home.
                if (load == 0) return true;
                trips[index] = trip;
                Debug.Log($"[CemeteryTransfers] Collected {load} at {trip.Cemetery} with {vehicle}.");
                return false;
            }
            if (load > 0)
            {
                // A burial is only a counter in the base game. Commit both sides together on arrival.
                var cemetery = EntityManager.GetComponentData<DeathcareFacility>(trip.Cemetery);
                var crematorium = EntityManager.GetComponentData<DeathcareFacility>(trip.Crematorium);
                cemetery.m_LongTermStoredCount -= load;
                crematorium.m_LongTermStoredCount += load;
                EntityManager.SetComponentData(trip.Cemetery, cemetery);
                EntityManager.SetComponentData(trip.Crematorium, crematorium);
                Debug.Log($"[CemeteryTransfers] Delivered {load} with {vehicle}. Cemetery {trip.Cemetery} now {cemetery.m_LongTermStoredCount}, crematorium {trip.Crematorium} queue {crematorium.m_LongTermStoredCount}.");
            }
            return true;
        }

        private void ReturnHome(Trip trip, ref PathOwner path, ref Target target, ref Hearse hearse)
        {
            hearse.m_State = (hearse.m_State & HearseFlags.Disabled) | HearseFlags.Returning;
            VehicleUtils.SetTarget(ref path, ref target, trip.Crematorium);
            EntityManager.SetComponentData(trip.Vehicle, hearse);
            EntityManager.SetComponentData(trip.Vehicle, path);
            EntityManager.SetComponentData(trip.Vehicle, target);
        }

        private bool Fail(Trip trip, uint frame, string reason)
        {
            failures.Add(new FailedPair { Cemetery = trip.Cemetery, Crematorium = trip.Crematorium,
                Frame = frame, Reason = reason, Returning = trip.Cargo > 0 });
            Debug.Log($"[CemeteryTransfers] Closed incomplete trip {trip.Vehicle} without changing storage. " +
                $"Reason={reason}, leg={(trip.Cargo > 0 ? "return" : "outbound")}, cemetery={trip.Cemetery}, crematorium={trip.Crematorium}.");
            return true;
        }

        public void SetDefaults(Context context)
        {
            trips.Clear();
            failures.Clear();
            waiting.Clear();
            onCooldown.Clear();
            rotation.Clear();
            scanned = false;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            // Version 1.0 stored a list of full cemeteries before the active trips.
            writer.Write(-2); // 1.2 appended route retry times; 1.3 also stores the dispatch order.
            writer.Write(trips.Count);
            foreach (var trip in trips)
            {
                writer.Write(trip.Cemetery); writer.Write(trip.Crematorium); writer.Write(trip.Vehicle);
                writer.Write(trip.Start); writer.Write(trip.Capacity); writer.Write(trip.Cargo);
            }
            writer.Write(failures.Count);
            foreach (var pair in failures)
            {
                writer.Write(pair.Cemetery); writer.Write(pair.Crematorium); writer.Write(pair.Frame);
            }
            writer.Write(rotation.Order.Count);
            foreach (var cemetery in rotation.Order) writer.Write(cemetery);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            SetDefaults(default);
            reader.Read(out int legacySiteCount);
            for (int i = 0; i < legacySiteCount; i++) reader.Read(out Entity _);
            reader.Read(out int count);
            var reserved = new HashSet<Entity>();
            for (int i = 0; i < count; i++)
            {
                Trip trip = default;
                reader.Read(out trip.Cemetery); reader.Read(out trip.Crematorium); reader.Read(out trip.Vehicle);
                reader.Read(out trip.Start); reader.Read(out trip.Capacity); reader.Read(out trip.Cargo);
                // Deserialization can map removed entities to null. Ignore an invalid or
                // duplicate reservation without touching the vehicle or either storage counter.
                if (trip.Cemetery == Entity.Null || trip.Crematorium == Entity.Null || trip.Vehicle == Entity.Null ||
                    trip.Cemetery == trip.Crematorium || trip.Vehicle == trip.Cemetery || trip.Vehicle == trip.Crematorium ||
                    trip.Capacity < 1 || trip.Capacity > MaxLoad || trip.Cargo < 0 || trip.Cargo > trip.Capacity ||
                    reserved.Contains(trip.Cemetery) || reserved.Contains(trip.Crematorium) || reserved.Contains(trip.Vehicle)) continue;
                reserved.Add(trip.Cemetery);
                reserved.Add(trip.Crematorium);
                reserved.Add(trip.Vehicle);
                trips.Add(trip);
            }
            if (legacySiteCount >= 0) return;
            reader.Read(out int failureCount);
            for (int i = 0; i < failureCount; i++)
            {
                FailedPair pair = default;
                reader.Read(out pair.Cemetery); reader.Read(out pair.Crematorium); reader.Read(out pair.Frame);
                if (pair.Cemetery != Entity.Null && pair.Crematorium != Entity.Null) failures.Add(pair);
            }
            if (legacySiteCount > -2) return;
            reader.Read(out int waitingCount);
            for (int i = 0; i < waitingCount; i++)
            {
                reader.Read(out Entity cemetery);
                rotation.Enqueue(cemetery);
            }
        }
    }
}
