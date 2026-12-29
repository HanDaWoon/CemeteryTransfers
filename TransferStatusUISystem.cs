using Colossal.UI.Binding;
using Game;
using Game.Common;
using Game.UI;
using Game.UI.InGame;
using Unity.Entities;
using Transform = Game.Objects.Transform;

namespace CemeteryTransfers
{
    public sealed partial class TransferStatusSection : InfoSectionBase
    {
        protected override string group => "CemeteryTransfers";
        private TransferSystem transfers;
        private Entity previous;
        private float nextCheck;
        protected override void Reset() { }
        protected override void OnProcess() { }
        public override void OnWriteProperties(IJsonWriter writer) { }
        protected override void OnUpdate()
        {
            float now = UnityEngine.Time.unscaledTime;
            if (selectedEntity == previous && now < nextCheck) return;
            previous = selectedEntity;
            nextCheck = now + 1f;
            transfers ??= World.GetOrCreateSystemManaged<TransferSystem>();
            visible = transfers.IsCemetery(selectedEntity);
        }
    }

    public sealed partial class TransferStatusUISystem : UISystemBase
    {
        private const string Group = "CemeteryTransfers";
        private SelectedInfoUISystem selection;
        private TransferSystem transfers;
        private NameSystem names;
        private RawValueBinding status;
        private Entity lastSite;
        private float nextRefresh;
        public override GameMode gameMode => GameMode.Game;

        protected override void OnCreate()
        {
            base.OnCreate();
            transfers = World.GetOrCreateSystemManaged<TransferSystem>();
            selection = World.GetOrCreateSystemManaged<SelectedInfoUISystem>();
            names = World.GetOrCreateSystemManaged<NameSystem>();
            selection.AddTopSection(World.GetOrCreateSystemManaged<TransferStatusSection>());
            AddBinding(status = new RawValueBinding(Group, "status", WriteStatus));
            AddBinding(new TriggerBinding<int, int, int, int>(Group, "follow", FollowHearse));
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            if (!status.active) { lastSite = Entity.Null; return; }
            var site = selection.selectedEntity;
            float now = UnityEngine.Time.unscaledTime;
            if (site == lastSite && now < nextRefresh) return;
            lastSite = site;
            nextRefresh = now + 1f;
            status.Update();
        }

        private bool Live(Entity entity) => entity != Entity.Null && EntityManager.Exists(entity) &&
            !EntityManager.HasComponent<Deleted>(entity) && !EntityManager.HasComponent<Game.Tools.Temp>(entity);

        // TryGetStatus has already checked the live assignment and native dispatch queue.
        private bool Trackable(Entity vehicle) => Live(vehicle) && EntityManager.HasComponent<Transform>(vehicle) &&
            !EntityManager.HasComponent<Game.Objects.Unspawned>(vehicle);

        private void FollowHearse(int siteIndex, int siteVersion, int vehicleIndex, int vehicleVersion)
        {
            // A selection, trip or entity version can change after the button was drawn.
            var site = selection.selectedEntity;
            if (site.Index != siteIndex || site.Version != siteVersion ||
                !transfers.TryGetStatus(site, out var current) ||
                current.Vehicle.Index != vehicleIndex || current.Vehicle.Version != vehicleVersion ||
                !Trackable(current.Vehicle)) return;
            selection.Focus(current.Vehicle);
        }

        private void WriteName(IJsonWriter writer, Entity entity)
        {
            if (Live(entity)) names.BindName(writer, entity);
            else writer.WriteNull();
        }

        private void WriteStatus(IJsonWriter w)
        {
            Entity site = selection.selectedEntity;
            if (!transfers.TryGetStatus(site, out var s)) { w.WriteNull(); return; }
            w.TypeBegin("CemeteryTransfers.Status");
            w.PropertyName("site"); w.Write(site.Index);
            w.PropertyName("version"); w.Write(site.Version);
            w.PropertyName("capacity"); w.Write(s.Capacity);
            w.PropertyName("used"); w.Write(s.Used);
            w.PropertyName("stored"); w.Write(s.Stored);
            w.PropertyName("needed"); w.Write(s.Needed);
            w.PropertyName("state"); w.Write(s.State);
            w.PropertyName("load"); w.Write(s.Load);
            w.PropertyName("crematorium"); WriteName(w, s.Crematorium);
            w.PropertyName("homeIndex"); w.Write(s.Crematorium.Index);
            w.PropertyName("vehicle");
            if (Trackable(s.Vehicle))
            {
                w.TypeBegin("CemeteryTransfers.Hearse");
                w.PropertyName("index"); w.Write(s.Vehicle.Index);
                w.PropertyName("version"); w.Write(s.Vehicle.Version);
                w.PropertyName("name"); WriteName(w, s.Vehicle);
                w.TypeEnd();
            }
            else w.WriteNull();
            w.PropertyName("retryMinutes"); w.Write(s.RetryMinutes);
            w.PropertyName("retryCrematorium"); WriteName(w, s.RetryCrematorium);
            w.PropertyName("retryIndex"); w.Write(s.RetryCrematorium.Index);
            w.PropertyName("failure"); w.Write(s.Failure ?? "");
            w.PropertyName("failedReturning"); w.Write(s.FailedReturning);
            w.TypeEnd();
        }
    }
}
