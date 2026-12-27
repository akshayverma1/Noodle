// Only linked into the disposable test drivers. The shipping mod never
// writes to Anarchy. Simulate the player using Anarchy's own control.
using System;
using System.Reflection;
using Unity.Entities;

namespace Noodle.Mod
{
    internal sealed class TestAnarchy
    {
        private readonly Func<bool> read;
        private readonly Action toggle;
        internal readonly bool Initial;
        internal bool Enabled => read();

        internal TestAnarchy(World world)
        {
            foreach (var system in world.Systems)
            {
                var type = system.GetType();
                if (type.FullName != "Anarchy.Systems.Common.AnarchyUISystem") continue;
                var get = type.GetProperty("AnarchyEnabled").GetGetMethod();
                var action = type.GetMethod("AnarchyToggled", BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance, null, Type.EmptyTypes, null);
                read = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), system, get);
                toggle = (Action)Delegate.CreateDelegate(typeof(Action), system, action);
                Initial = Enabled;
                return;
            }
            throw new Exception("Anarchy was requested but its UI system is missing.");
        }

        internal void Set(bool value)
        {
            if (Enabled != value) toggle();
            if (Enabled != value) throw new Exception("Anarchy did not switch.");
        }

        internal void Restore() => Set(Initial);
    }
}
