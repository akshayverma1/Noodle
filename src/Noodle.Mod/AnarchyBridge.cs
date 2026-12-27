using System;
using Unity.Entities;

namespace Noodle.Mod
{
    // Register with Anarchy so its own controls and per-error settings apply.
    // Only observe its state. It belongs to the player, even between tools.
    internal sealed class AnarchyBridge
    {
        private Func<bool> read;
        internal bool Available => read != null;
        internal bool Enabled { get; private set; }

        internal void Enter(World world, string id)
        {
            if (Available) { Refresh(); return; }
            try
            {
                foreach (var system in world.Systems)
                {
                    var type = system.GetType();
                    if (type.FullName != "Anarchy.Systems.Common.AnarchyUISystem") continue;
                    var getter = type.GetProperty("AnarchyEnabled")?.GetGetMethod();
                    if (getter?.ReturnType != typeof(bool)) return;
                    type.GetMethod("TryAddTool", new[] { typeof(string) })?.Invoke(system, new object[] { id });
                    read = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), system, getter);
                    Enabled = read();
                    return;
                }
            }
            catch (Exception e) { Disconnect(e); }
        }

        internal bool Refresh()
        {
            if (!Available) return false;
            bool was = Enabled;
            try { Enabled = read(); }
            catch (Exception e) { Disconnect(e); }
            return was != Enabled;
        }

        private void Disconnect(Exception error)
        {
            Mod.Log.Warn("Could not read Anarchy’s current setting. " + error.Message);
            read = null;
            Enabled = false;
        }
    }
}
