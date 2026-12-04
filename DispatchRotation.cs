using System;
using System.Collections.Generic;
using Unity.Entities;

namespace CemeteryTransfers
{
    internal sealed class DispatchRotation
    {
        internal readonly LinkedList<Entity> Order = new LinkedList<Entity>();
        private readonly HashSet<Entity> members = new HashSet<Entity>();
        private readonly List<Entity> newcomers = new List<Entity>();

        internal void Clear()
        {
            Order.Clear();
            members.Clear();
        }

        internal void Enqueue(Entity cemetery)
        {
            if (cemetery != Entity.Null && members.Add(cemetery)) Order.AddLast(cemetery);
        }

        internal void Refresh(Dictionary<Entity, int> loads)
        {
            for (var node = Order.First; node != null;)
            {
                var next = node.Next;
                if (!loads.ContainsKey(node.Value))
                {
                    members.Remove(node.Value);
                    Order.Remove(node);
                }
                node = next;
            }
            newcomers.Clear();
            foreach (var site in loads.Keys)
                if (!members.Contains(site)) newcomers.Add(site);
            // Simultaneous arrivals get a deterministic order regardless of ECS chunk order.
            newcomers.Sort();
            foreach (var site in newcomers) Enqueue(site);
        }

        internal void Dispatch(int availableHomes, uint frame, Func<Entity, uint, bool> trySend)
        {
            var node = Order.First;
            for (int remaining = Order.Count; remaining > 0 && availableHomes > 0; remaining--)
            {
                var next = node.Next;
                if (trySend(node.Value, frame))
                {
                    Order.Remove(node);
                    Order.AddLast(node);
                    availableHomes--;
                }
                node = next;
            }
        }
    }
}
