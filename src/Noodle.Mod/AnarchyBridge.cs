using System;
using System.Reflection;
using Unity.Entities;

namespace Noodle.Mod
{
    // Optional integration. Use the existing world instance and the mod's own
    // toggle so its UI, keyboard shortcut and error preferences stay in sync.
    // No reference to Anarchy is required to install or load Noodle.
    internal sealed class AnarchyBridge
    {
        private Func<bool> read;
        private Action toggle;
        private bool previous;
        internal bool Available => read != null;
        internal bool Enabled { get; private set; }

        internal void Enter(World world, string id)
        {
            if (Available) return;
            try
            {
                foreach (var system in world.Systems)
                {
                    var type = system.GetType();
                    if (type.FullName != "Anarchy.Systems.Common.AnarchyUISystem") continue;
                    var getter = type.GetProperty("AnarchyEnabled")?.GetGetMethod();
                    // Anarchy 1.8.1 exposes a public getter and registration
                    // method. Its named UI action is an instance method.
                    var action = type.GetMethod("AnarchyToggled", BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.Instance, null, Type.EmptyTypes, null);
                    if (getter?.ReturnType != typeof(bool) || action?.ReturnType != typeof(void))
                    {
                        Mod.Log.Warn("This Anarchy version has a different toggle. Keeping its current settings.");
                        return;
                    }
                    type.GetMethod("TryAddTool", new[] { typeof(string) })?.Invoke(system, new object[] { id });
                    var current = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), system, getter);
                    toggle = (Action)Delegate.CreateDelegate(typeof(Action), system, action);
                    previous = current();
                    read = current;
                    if (!previous) toggle();
                    Enabled = current();
                    Mod.Log.Info($"Anarchy active {Enabled}, previous {previous}");
                    return;
                }
            }
            catch (Exception e) { Disconnect(e); }
        }

        internal bool Refresh(bool change = false)
        {
            if (!Available) return false;
            bool was = Enabled;
            try
            {
                if (change) toggle();
                Enabled = read();
            }
            catch (Exception e) { Disconnect(e); }
            return was != Enabled;
        }

        internal void Leave()
        {
            if (!Available) return;
            try
            {
                if (read() != previous) toggle();
                Mod.Log.Info($"Anarchy restored {read()}");
            }
            catch (Exception e) { Mod.Log.Warn("Could not restore Anarchy. " + e.Message); }
            Clear();
        }

        private void Disconnect(Exception error)
        {
            Mod.Log.Warn("Anarchy integration unavailable. " + error.Message);
            Leave();
            Clear();
        }

        private void Clear()
        {
            toggle = null;
            read = null;
            Enabled = false;
        }
    }
}
