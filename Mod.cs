using System.Reflection;
using Game;
using Game.Modding;
using Game.Simulation;
using UnityEngine;

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.3.1.0")]

namespace CemeteryTransfers
{
    public sealed class Mod : IMod
    {
        public void OnLoad(UpdateSystem updates)
        {
            updates.UpdateBefore<TransferSystem, HearseAISystem>(SystemUpdatePhase.GameSimulation);
            Debug.Log("[CemeteryTransfers] Loaded v1.3.1 (round-robin cemetery transfers below 5% free space).");
        }

        public void OnDispose() { }
    }
}
