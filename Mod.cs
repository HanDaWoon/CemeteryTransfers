using System.Reflection;
using Game;
using Game.Modding;
using Game.Simulation;
using UnityEngine;

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.4.0.0")]

namespace CemeteryTransfers
{
    public sealed class Mod : IMod
    {
        public void OnLoad(UpdateSystem updates)
        {
            updates.UpdateBefore<TransferSystem, HearseAISystem>(SystemUpdatePhase.GameSimulation);
            updates.UpdateAt<TransferStatusUISystem>(SystemUpdatePhase.UIUpdate);
            Debug.Log("[CemeteryTransfers] Loaded v1.4.0 (cemetery transfer status and dispatch below 5% free space).");
        }

        public void OnDispose() { }
    }
}
